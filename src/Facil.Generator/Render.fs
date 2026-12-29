module internal Facil.Render

open System
open System.Data
open System.Text.Encodings.Web
open System.Text.Json


let private indent (lines: string list) = lines |> List.map (fun s -> "  " + s)


let private dateOnlyToDateTimeExpr valueExpr =
    $"DateTime({valueExpr}.Year, {valueExpr}.Month, {valueExpr}.Day)"


let private sqlRecordValueExpr optionModule isNullable typeInfo valueExpr =
    if typeInfo.SqlClientValueBridge = DateOnlyBackedByDateTime then
        if isNullable then
            let mappedValueExpr = dateOnlyToDateTimeExpr "x"
            $"({valueExpr} |> {optionModule}.map (fun x -> {mappedValueExpr}) |> {optionModule}.toDbNull)"
        else
            dateOnlyToDateTimeExpr valueExpr
    elif typeInfo.SqlClientValueBridge = ArrayBackedBySqlVector then
        // SqlMetaData doesn't support VECTOR, but SQL Server converts JSON arrays to VECTOR
        if isNullable then
            $"({valueExpr} |> {optionModule}.toDbNull |> vectorToJson)"
        else
            $"vectorToJson {valueExpr}"
    elif isNullable then
        $"{optionModule}.toDbNull {valueExpr}"
    else
        valueExpr


let private tempTableValueExpr optionModule isNullable typeInfo valueExpr =
    if typeInfo.SqlClientValueBridge = ArrayBackedBySqlVector then
        if isNullable then
            $"({valueExpr} |> {optionModule}.toDbNull |> toSqlVector)"
        else
            $"toSqlVector {valueExpr}"
    else
        sqlRecordValueExpr optionModule isNullable typeInfo valueExpr


let private sqlOutputParameterValueExpr optionSome (typeInfo: SqlTypeInfo) valueExpr =
    if typeInfo.SqlClientValueBridge = DateOnlyBackedByDateTime then
        $"{valueExpr} |> unbox<DateTime> |> DateOnly.FromDateTime |> {optionSome}"
    elif typeInfo.SqlClientValueBridge = ArrayBackedBySqlVector then
        $"{valueExpr} |> sqlVectorToArray |> {optionSome}"
    else
        $"{valueExpr} |> unbox<{typeInfo.FSharpTypeString}> |> {optionSome}"


let private renderScalarSqlParameter (p: Parameter) (ti: SqlTypeInfo) valueExpr =
    let directionArg =
        if p.IsOutput then
            "Direction = ParameterDirection.InputOutput, "
        else
            ""

    if ti.SqlDbType = SqlDbType.Vector then
        // Not all target frameworks have SqlDbType.Vector
        $"""SqlParameter("{p.Name}", enum<SqlDbType> {int SqlDbType.Vector}, {directionArg}Value = toSqlVectorOrNullVector {getVectorDimensions p.Size} ({valueExpr}))"""
    elif ti.SqlDbType = SqlDbType.Json then
        // Not all target frameworks have SqlDbType.Json
        $"""SqlParameter("{p.Name}", enum<SqlDbType> {int SqlDbType.Json}, {directionArg}Value = {valueExpr})"""
    elif isSizeRelevantForSqlParameter ti.SqlDbType then
        $"""SqlParameter("{p.Name}", SqlDbType.{ti.SqlDbType}, Size = {p.Size}, {directionArg}Value = {valueExpr})"""
    elif isPrecisionAndScaleRelevantForSqlParameter ti.SqlDbType then
        $"""SqlParameter("{p.Name}", SqlDbType.{ti.SqlDbType}, Precision = {p.Precision}uy, Scale = {p.Scale}uy, {directionArg}Value = {valueExpr})"""
    elif ti.SqlDbType = SqlDbType.Udt then
        $"""SqlParameter("{p.Name}", SqlDbType.Udt, UdtTypeName = "{ti.SqlType}", {directionArg}Value = {valueExpr})"""
    else
        $"""SqlParameter("{p.Name}", SqlDbType.{ti.SqlDbType}, {directionArg}Value = {valueExpr})"""


let private renderTableDto (cfg: RuleSet) (dto: TableDto) =
    let rule = RuleSet.getEffectiveTableDtoRuleFor dto.SchemaName dto.Name cfg
    let optionType = if rule.Voption then "voption" else "option"

    [
        ""
        ""
        $"type ``%s{dto.Name}`` ="
        yield!
            indent [
                "{"
                yield!
                    indent [
                        for c in dto.Columns do
                            $"""``%s{c.PascalCaseName}``: %s{c.TypeInfo.FSharpTypeString}%s{if c.IsNullable then " " + optionType else ""}"""
                    ]
                "}"

                match dto.PrimaryKeyColumns with
                | [] -> ()
                | first :: rest ->
                    ""
                    $"static member getPrimaryKey (dto: ``%s{dto.Name}``) ="

                    yield!
                        indent [
                            match rest with
                            | [] -> $"dto.``%s{first.PascalCaseName}``"
                            | _ ->
                                "{|"

                                yield!
                                    indent [
                                        for c in first :: rest do
                                            $"""``%s{c.PascalCaseName}`` = dto.``%s{c.PascalCaseName}``"""
                                    ]

                                "|}"
                        ]

                if rule.MappingCtor then
                    ""
                    $"static member inline create dto : ``%s{dto.Name}`` ="

                    yield!
                        indent [
                            "{"

                            yield!
                                indent [
                                    for c in dto.Columns do
                                        $"``%s{c.PascalCaseName}`` = (^a: (member ``%s{c.PascalCaseName}``: _) dto)"
                                ]

                            "}"
                        ]


            ]
    ]


let private renderTableDtos (cfg: RuleSet) (dtos: TableDto list) =
    if dtos.IsEmpty then
        []
    else
        let dtosBySchemaName = dtos |> List.groupBy (fun t -> t.SchemaName)

        [
            "module TableDtos ="
            for schemaName, dtos in dtosBySchemaName do
                yield!
                    indent [
                        ""
                        ""
                        $"module ``{schemaName}`` ="
                        for dto in dtos do
                            yield! indent (renderTableDto cfg dto)
                    ]
            ""
            ""
        ]


let private renderTableType cfg (t: TableType) =
    let rule = RuleSet.getEffectiveTableTypeRuleFor t.SchemaName t.Name cfg
    let optionType = if rule.Voption then "voption" else "option"
    let optionModule = if rule.Voption then "ValueOption" else "Option"

    [
        ""
        ""
        $"let private ``{t.Name}_meta`` ="
        yield!
            indent [
                "[|"
                yield!
                    indent [
                        for c in t.Columns do
                            if c.TypeInfo.SqlDbType = SqlDbType.Udt then
                                $"""SqlMetaData("{c.StringEscapedName}", SqlDbType.Udt, typeof<{c.TypeInfo.FSharpTypeString}>, "{c.TypeInfo.SqlType}")"""
                            elif c.TypeInfo.SqlDbType = SqlDbType.Json || c.TypeInfo.SqlDbType = SqlDbType.Vector then
                                // SqlMetaData doesn't support these, but SQL Server converts them from NVARCHAR
                                $"""SqlMetaData("{c.StringEscapedName}", SqlDbType.NVarChar, -1L)"""
                            elif isPrecisionAndScaleRelevantForSqlMetaData c.TypeInfo.SqlDbType then
                                $"""SqlMetaData("{c.StringEscapedName}", SqlDbType.{c.TypeInfo.SqlDbType}, {c.PrecisionForSqlMetaData}uy, {c.Scale}uy)"""
                            elif isSizeRelevantForSqlMetaData c.TypeInfo.SqlDbType then
                                $"""SqlMetaData("{c.StringEscapedName}", SqlDbType.{c.TypeInfo.SqlDbType}, {c.SizeForSqlMetaData}L)"""
                            else
                                $"""SqlMetaData("{c.StringEscapedName}", SqlDbType.{c.TypeInfo.SqlDbType})"""
                    ]
                "|]"
            ]
        ""
        ""
        $"type ``{t.Name}`` (__: InternalUseOnly) ="
        yield!
            indent [
                $"inherit SqlDataRecord (``{t.Name}_meta``)"
                ""
                "static member create"
                yield!
                    indent [
                        "("
                        yield!
                            indent [
                                yield!
                                    t.Columns
                                    |> List.map (fun c ->
                                        $"""``{c.Name}``: {c.TypeInfo.FSharpTypeString}{if c.IsNullable then " " + optionType else ""}"""
                                    )
                                    |> List.mapAllExceptLast (fun s -> s + ",")
                            ]
                        ") ="
                        $"let x = ``{t.Name}``(InternalUseOnly.Value)"
                        "x.SetValues("
                        yield!
                            indent [
                                yield!
                                    t.Columns
                                    |> List.map (fun c ->
                                        sqlRecordValueExpr optionModule c.IsNullable c.TypeInfo $"``{c.Name}``"
                                    )
                                    |> List.mapAllExceptLast (fun s -> s + ",")
                            ]
                        ")"
                        "|> ignore"
                        "x"
                    ]
                if not rule.SkipParamDto then
                    ""
                    "static member inline create (dto: ^a) ="

                    yield!
                        indent [
                            $"let x = ``{t.Name}``(InternalUseOnly.Value)"
                            "x.SetValues("
                            yield!
                                indent [
                                    yield!
                                        t.Columns
                                        |> List.map (fun c ->
                                            let typeSuffix = if c.IsNullable then " " + optionType else ""

                                            let dtoValueExpr =
                                                $"(^a: (member ``{c.Name}``: {c.TypeInfo.FSharpTypeString}{typeSuffix}) dto)"

                                            sqlRecordValueExpr optionModule c.IsNullable c.TypeInfo dtoValueExpr
                                        )
                                        |> List.mapAllExceptLast (fun s -> s + ",")
                                ]
                            ")"
                            "|> ignore"
                            "x"
                        ]
            ]
    ]


let private renderTableTypes cfg (types: TableType list) =
    if types.IsEmpty then
        []
    else
        let tsBySchemaName = types |> List.groupBy (fun t -> t.SchemaName)

        [
            "module TableTypes ="
            for schemaName, ts in tsBySchemaName do
                yield!
                    indent [
                        ""
                        ""
                        $"module ``{schemaName}`` ="
                        for t in ts do
                            yield! indent (renderTableType cfg t)
                    ]
            ""
            ""
        ]


let private renderProcOrScript (cfg: RuleSet) (tableDtos: TableDto list) (executable: Choice<StoredProcedure, Script>) =
    let rule =
        match executable with
        | Choice1Of2 sp ->
            RuleSet.getEffectiveProcedureRuleFor sp.SchemaName sp.Name cfg
            |> EffectiveProcedureOrScriptRule.fromEffectiveProcedureRule
        | Choice2Of2 s ->
            RuleSet.getEffectiveScriptRuleFor s.GlobMatchOutput cfg
            |> EffectiveProcedureOrScriptRule.fromEffectiveScriptRule

    let nameForLogs =
        match executable with
        | Choice1Of2 sp -> $"Stored procedure {sp.SchemaName}.{sp.Name}"
        | Choice2Of2 s -> $"Script {s.GlobMatchOutput}"

    let className =
        match executable with
        | Choice1Of2 sp -> sp.Name
        | Choice2Of2 s -> s.NameWithoutExtension

    let resultSet =
        match executable with
        | Choice1Of2 sp -> sp.ResultSet
        | Choice2Of2 s -> s.ResultSet

    let parameters =
        match executable with
        | Choice1Of2 sp -> sp.Parameters
        | Choice2Of2 s -> s.Parameters

    let tempTables =
        match executable with
        | Choice1Of2 p -> p.TempTables
        | Choice2Of2 s -> s.TempTables

    let inOptionModule = if rule.VoptionIn then "ValueOption" else "Option"
    let inOptionType = if rule.VoptionIn then "voption" else "option"
    let outOptionType = if rule.VoptionOut then "voption" else "option"
    let outOptionSome = if rule.VoptionOut then "ValueSome" else "Some"
    let outOptionNone = if rule.VoptionOut then "ValueNone" else "None"
    let getTempTableColumnParamName (c: OutputColumn) = c.Name.Value |> String.firstLower

    let getItemReturnTypeExpr, getItemRecordStart, getItemRecordEnd, (getColName: OutputColumn -> string) =
        match rule.Result with
        | Auto ->
            match tableDtos |> TableDto.findAutoMatches resultSet rule cfg with
            | [] -> "", "{|", "|}", (fun c -> c.Name.Value)
            | [ dto ] ->
                $" : TableDtos.``{dto.SchemaName}``.``{dto.Name}``", "{", "}", (fun c -> c.PascalCaseName.Value)
            | dtos ->
                let matchingTableDtoStr =
                    dtos
                    |> List.map (fun dto -> $"{dto.SchemaName}.{dto.Name}")
                    |> String.concat ", "

                logWarning
                    $"Output of {nameForLogs |> String.firstLower} matches more than one table DTO. Falling back to anonymous record. To remove this warning, specify a matching rule that uses a specific table type or anonymous record. The matching table DTOs are: %s{matchingTableDtoStr}"

                "", "{|", "|}", (fun c -> c.Name.Value)
        | AnonymousRecord -> "", "{|", "|}", (fun c -> c.Name.Value)
        | NominalRecord -> "", "{", "}", (fun c -> c.Name.Value)
        | Custom name ->
            match tableDtos |> List.tryFind (fun dto -> $"{dto.SchemaName}.{dto.Name}" = name) with
            | None -> $" : %s{name}", "{", "}", (fun c -> c.Name.Value)
            | Some dto when dto |> TableDto.canBeUsedBy resultSet rule cfg ->
                $" : TableDtos.``{dto.SchemaName}``.``{dto.Name}``", "{", "}", (fun c -> c.PascalCaseName.Value)
            | Some dto ->
                failwithError
                    $"{nameForLogs} specifies result table DTO {dto.SchemaName}.{dto.Name}, but the result set does not match the DTO."

    let nominalTypeDef =
        match rule.Result, resultSet with
        | _, None -> []
        | _, Some [ c ] when c.Name.IsNone || not rule.RecordIfSingleCol -> []
        | NominalRecord, Some cols -> [
            ""
            ""
            $"type ``{className}_Result`` ="
            yield!
                indent [
                    "{"
                    yield!
                        indent [
                            for c in cols do
                                $"""``%s{c.Name.Value}``: %s{c.TypeInfo.FSharpTypeString}{if c.IsNullable then " " + outOptionType else ""}"""
                        ]
                    "}"
                ]
          ]
        | _ -> []

    let nominalParamDtoDef =
        if parameters.IsEmpty && tempTables.IsEmpty then
            []
        else
            match rule.ParamDto with
            | Skip
            | Inline -> []
            | Nominal -> [
                ""
                ""
                $"type ``{className}_Params`` ="
                yield!
                    indent [
                        "{"
                        yield!
                            indent [
                                for p in parameters do

                                    let dtoName =
                                        rule
                                        |> EffectiveProcedureOrScriptRule.getParam p.FSharpParamName
                                        |> fun p -> p.DtoName
                                        |> Option.defaultValue (p.FSharpParamName |> String.firstUpper)

                                    match p.TypeInfo with
                                    | Scalar ti ->
                                        if p.FSharpDefaultValueString = Some "null" || p.IsOutput then
                                            $"``%s{dtoName}``: %s{ti.FSharpTypeString} %s{inOptionType}"
                                        else
                                            $"``%s{dtoName}``: %s{ti.FSharpTypeString}"
                                    | Table tt ->
                                        $"``%s{dtoName}``: seq<TableTypes.``%s{tt.SchemaName}``.``%s{tt.Name}``>"

                                for tt in tempTables do
                                    $"``{tt.FSharpName |> String.firstUpper}``: seq<``{className}``.``{tt.FSharpName}``>"
                            ]
                        "}"
                    ]
              ]

    let hasOutParams = parameters |> List.exists (fun p -> p.IsOutput)
    let useRetVal = rule.UseReturnValue
    let wrapResult = hasOutParams || useRetVal

    let wrapResultDef = [
        "let wrapResultWithOutParams (sqlParams: SqlParameter []) result ="
        yield!
            indent [
                "{|"
                yield!
                    indent [
                        "Result = result"
                        if hasOutParams then
                            "Out ="

                            yield!
                                indent [
                                    "{|"
                                    yield!
                                        indent [
                                            yield!
                                                parameters
                                                |> List.indexed
                                                |> List.filter (fun (_, p) -> p.IsOutput)
                                                |> List.map (fun (i, p) ->
                                                    let typeInfo =
                                                        match p.TypeInfo with
                                                        | Scalar ti -> ti
                                                        | Table _ ->
                                                            failwith
                                                                $"Parsed parameter '{p.Name}' as both table and output, which is impossible"

                                                    let providerValueExpr = $"sqlParams[{i}].Value"

                                                    let valueExpr =
                                                        sqlOutputParameterValueExpr
                                                            outOptionSome
                                                            typeInfo
                                                            providerValueExpr

                                                    let isNullExpr =
                                                        if typeInfo.SqlClientValueBridge = ArrayBackedBySqlVector then
                                                            $"isNullVector {providerValueExpr}"
                                                        else
                                                            $"{providerValueExpr} = box DBNull.Value"

                                                    $"``{p.FSharpParamName}`` = if {isNullExpr} then {outOptionNone} else {valueExpr}"
                                                )
                                        ]
                                    "|}"
                                ]
                        if useRetVal then
                            $"ReturnValue = sqlParams[{parameters.Length}].Value |> unbox<int>"
                    ]
                "|}"
            ]
        ""
    ]

    if parameters.IsEmpty && tempTables.IsEmpty then
        [
            yield! nominalTypeDef
            ""
            ""
            $"type ``{className}`` private (connStr: string, conn: SqlConnection, tran: SqlTransaction) ="
            ""
            yield!
                indent [
                    "let configureCmd userConfigureCmd (cmd: SqlCommand) ="
                    yield!
                        indent [
                            match executable with
                            | Choice1Of2 sp ->
                                "cmd.CommandType <- CommandType.StoredProcedure"
                                $"cmd.CommandText <- \"{sp.SchemaName}.{sp.Name}\""
                            | Choice2Of2 s ->
                                // Known limitation: SQL text containing F#'s raw-string delimiter (""") can make generated source invalid.
                                // This is not a deliberate design decision; we are leaving it as-is until users report a real case.
                                $"cmd.CommandText <- \"\"\"-- %s{s.GlobMatchOutput.Replace('\\', '/')}%s{Environment.NewLine}%s{s.Source.Split '\n' |> String.concat Environment.NewLine}\"\"\""
                            "userConfigureCmd cmd"
                        ]
                    ""
                    match resultSet with
                    | None -> ()
                    | Some [ c ] when c.Name.IsNone || not rule.RecordIfSingleCol ->
                        "let initOrdinals = ignore<SqlDataReader>"
                        ""
                        "let getItem (reader: SqlDataReader) ="

                        yield!
                            indent [
                                if c.IsNullable then
                                    $"if reader.IsDBNull 0 then {outOptionNone} else reader.{c.TypeInfo.SqlDataReaderGetMethodName} 0 |> {outOptionSome}"
                                else
                                    $"reader.{c.TypeInfo.SqlDataReaderGetMethodName} 0"
                            ]

                        ""
                    | Some cols ->
                        for c in cols do
                            $"let mutable ``ordinal_{c.Name.Value}`` = 0"

                        ""
                        "let initOrdinals (reader: SqlDataReader) ="

                        yield!
                            indent [
                                for c in cols do
                                    $"``ordinal_{c.Name.Value}`` <- reader.GetOrdinal \"{c.StringEscapedName.Value}\""
                            ]

                        ""

                        $"let getItem (reader: SqlDataReader){getItemReturnTypeExpr} ="

                        yield!
                            indent [
                                for c in cols do
                                    if c.IsNullable then
                                        $"let ``{c.Name.Value}`` = if reader.IsDBNull ``ordinal_{c.Name.Value}`` then {outOptionNone} else reader.{c.TypeInfo.SqlDataReaderGetMethodName} ``ordinal_{c.Name.Value}`` |> {outOptionSome}"
                                    else
                                        $"let ``{c.Name.Value}`` = reader.{c.TypeInfo.SqlDataReaderGetMethodName} ``ordinal_{c.Name.Value}``"

                                if cols.Length > 100 then // Arbitrary amount for a big record
                                    "reader.IsClosed |> ignore  // Disable compiler optimization that causes stack overflow at runtime for large records"
                            ]

                        yield!
                            indent [
                                getItemRecordStart
                                yield!
                                    indent [
                                        for c in cols do
                                            $"``{getColName c}`` = ``{c.Name.Value}``"
                                    ]
                                getItemRecordEnd
                            ]

                        ""

                    "[<EditorBrowsable(EditorBrowsableState.Never)>]"
                    "new() ="
                    yield!
                        indent [
                            "failwith \"This constructor is for aiding reflection and type constraints only\""
                            $"``{className}``(null, null, null)"
                        ]
                    ""

                    if wrapResult then
                        yield! wrapResultDef

                    "[<EditorBrowsable(EditorBrowsableState.Never)>]"
                    "member val configureConn : SqlConnection -> unit = ignore with get, set"
                    ""
                    "[<EditorBrowsable(EditorBrowsableState.Never)>]"
                    "member val userConfigureCmd : SqlCommand -> unit = ignore with get, set"
                    ""
                    "member this.ConfigureCommand(configureCommand: SqlCommand -> unit) ="
                    yield! indent [ "this.userConfigureCmd <- configureCommand"; "this" ]
                    ""

                    // Static constructors

                    "static member WithConnection(connectionString, ?configureConnection: SqlConnection -> unit) ="
                    yield!
                        indent [
                            $"``{className}``(connectionString, null, null).ConfigureConnection(?configureConnection=configureConnection)"
                        ]
                    ""
                    $"static member WithConnection(connection, ?transaction) = ``{className}``(null, connection, defaultArg transaction null)"
                    ""
                    "member private this.ConfigureConnection(?configureConnection: SqlConnection -> unit) ="
                    yield!
                        indent [
                            "match configureConnection with"
                            "| None -> ()"
                            "| Some config -> this.configureConn <- config"
                            "this"
                        ]
                    ""

                    // Execute methods

                    let asyncOverTaskFor (taskMethodName: string) (asyncMethodName: string) = [
                        $"member this.{asyncMethodName}() ="
                        yield!
                            indent [
                                "async {"
                                yield!
                                    indent [
                                        "let! ct = Async.CancellationToken"
                                        $"return! this.{taskMethodName}(ct) |> Async.AwaitTask"
                                    ]
                                "}"
                            ]
                    ]

                    match resultSet with
                    | None ->
                        "member this.ExecuteAsync(?cancellationToken) ="

                        yield!
                            indent [
                                "executeNonQueryAsync connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) [] (defaultArg cancellationToken CancellationToken.None)"
                                if wrapResult then
                                    "|> Task.map wrapResultWithOutParams"
                            ]

                        ""
                        yield! asyncOverTaskFor "ExecuteAsync" "AsyncExecute"
                        ""
                        "member this.Execute() ="

                        yield!
                            indent [
                                "executeNonQuery connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) []"
                                if wrapResult then
                                    "|> wrapResultWithOutParams"
                            ]

                    | Some _ ->
                        "member this.ExecuteAsync(?cancellationToken) ="

                        yield!
                            indent [
                                "executeQueryEagerAsync connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) initOrdinals getItem [] (defaultArg cancellationToken CancellationToken.None)"
                                if wrapResult then
                                    "|> Task.map wrapResultWithOutParams"
                            ]

                        ""
                        yield! asyncOverTaskFor "ExecuteAsync" "AsyncExecute"
                        ""
                        "member this.ExecuteAsyncWithSyncRead(?cancellationToken) ="

                        yield!
                            indent [
                                "executeQueryEagerAsyncWithSyncRead connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) initOrdinals getItem [] (defaultArg cancellationToken CancellationToken.None)"
                                if wrapResult then
                                    "|> Task.map wrapResultWithOutParams"
                            ]

                        ""
                        yield! asyncOverTaskFor "ExecuteAsyncWithSyncRead" "AsyncExecuteWithSyncRead"
                        ""
                        "member this.Execute() ="

                        yield!
                            indent [
                                "executeQueryEager connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) initOrdinals getItem []"
                                if wrapResult then
                                    "|> wrapResultWithOutParams"
                            ]

                        ""
                        "member this.LazyExecuteAsync(?cancellationToken) ="

                        yield!
                            indent [
                                "executeQueryLazyAsync connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) initOrdinals getItem [] (defaultArg cancellationToken CancellationToken.None)"
                            ]

                        ""
                        "member this.LazyExecuteAsyncWithSyncRead(?cancellationToken) ="

                        yield!
                            indent [
                                "executeQueryLazyAsyncWithSyncRead connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) initOrdinals getItem [] (defaultArg cancellationToken CancellationToken.None)"
                            ]

                        ""
                        "member this.LazyExecute() ="

                        yield!
                            indent [
                                "executeQueryLazy connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) initOrdinals getItem []"
                            ]

                        ""
                        "member this.ExecuteSingleAsync(?cancellationToken) ="

                        yield!
                            indent [
                                $"""executeQuerySingleAsync{if rule.VoptionOut then "Voption" else ""} connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) initOrdinals getItem [] (defaultArg cancellationToken CancellationToken.None)"""
                                if wrapResult then
                                    "|> Task.map wrapResultWithOutParams"
                            ]

                        ""
                        yield! asyncOverTaskFor "ExecuteSingleAsync" "AsyncExecuteSingle"
                        ""
                        "member this.ExecuteSingle() ="

                        yield!
                            indent [
                                $"""executeQuerySingle{if rule.VoptionOut then "Voption" else ""} connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) initOrdinals getItem []"""
                                if wrapResult then
                                    "|> wrapResultWithOutParams"
                            ]

                        ""
                        "/// Returns a value wrapping a SqlDataReader. The wrapper should be bound with 'use!' to ensure disposal of all resources managed by Facil for this query."
                        "member this.ExecuteReaderAsync(?cancellationToken) ="

                        yield!
                            indent [
                                "executeReaderAsync connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) [] (defaultArg cancellationToken CancellationToken.None)"
                            ]

                        ""
                        "/// Returns a value wrapping a SqlDataReader. The wrapper should be bound with 'use!' to ensure disposal of all resources managed by Facil for this query."
                        yield! asyncOverTaskFor "ExecuteReaderAsync" "AsyncExecuteReader"
                        ""
                        "/// Returns a value wrapping a SqlDataReader. The wrapper should be bound with 'use' to ensure disposal of all resources managed by Facil for this query."
                        "member this.ExecuteReader() ="

                        yield!
                            indent [
                                "executeReader connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) []"
                            ]

                        ""
                        "/// Same as ExecuteReaderAsync, but uses CommandBehavior.SingleRow. Returns a value wrapping a SqlDataReader. The wrapper should be bound with 'use!' to ensure disposal of all resources managed by Facil for this query."
                        "member this.ExecuteReaderSingleAsync(?cancellationToken) ="

                        yield!
                            indent [
                                """executeReaderSingleAsync connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) [] (defaultArg cancellationToken CancellationToken.None)"""
                            ]

                        ""
                        "/// Same as AsyncExecuteReader, but uses CommandBehavior.SingleRow. Returns a value wrapping a SqlDataReader. The wrapper should be bound with 'use!' to ensure disposal of all resources managed by Facil for this query."
                        yield! asyncOverTaskFor "ExecuteReaderSingleAsync" "AsyncExecuteReaderSingle"
                        ""
                        "/// Same as ExecuteReader, but uses CommandBehavior.SingleRow. Returns a value wrapping a SqlDataReader. The wrapper should be bound with 'use' to ensure disposal of all resources managed by Facil for this query."
                        "member this.ExecuteReaderSingle() ="

                        yield!
                            indent [
                                """executeReaderSingle connStr conn tran this.configureConn (configureCmd this.userConfigureCmd) []"""
                            ]
                ]
        ]

    else // Has parameters or temp tables
        [
            if not tempTables.IsEmpty then
                ""
                ""
                $"module ``{className}`` ="

            for tt in tempTables do
                ""
                ""

                yield!
                    indent [
                        $"type ``{tt.FSharpName}`` (__: InternalUseOnly, fields: obj []) ="
                        yield!
                            indent [
                                ""
                                "[<EditorBrowsable(EditorBrowsableState.Never)>]"
                                "member _.Fields = fields"
                                ""
                                "static member create"
                                yield!
                                    indent [
                                        "("
                                        yield!
                                            indent [
                                                yield!
                                                    tt.Columns
                                                    |> List.map (fun c ->
                                                        $"""``{getTempTableColumnParamName c}``: {c.TypeInfo.FSharpTypeString}{if c.IsNullable then " " + inOptionType else ""}"""
                                                    )
                                                    |> List.mapAllExceptLast (fun s -> s + ",")
                                            ]
                                        $") : ``{tt.FSharpName}`` ="
                                        "[|"
                                        yield!
                                            indent [
                                                yield!
                                                    tt.Columns
                                                    |> List.map (fun c ->
                                                        tempTableValueExpr
                                                            inOptionModule
                                                            c.IsNullable
                                                            c.TypeInfo
                                                            $"``{getTempTableColumnParamName c}``"
                                                        + " |> box"
                                                    )
                                            ]
                                        "|]"
                                        $"|> fun fields -> ``{tt.FSharpName}``(InternalUseOnly.Value, fields)"
                                    ]
                                if rule.ParamDto <> Skip then
                                    ""
                                    $"static member inline create (dto: ^a) : ``{tt.FSharpName}`` ="

                                    yield!
                                        indent [
                                            "[|"
                                            yield!
                                                indent [
                                                    yield!
                                                        tt.Columns
                                                        |> List.map (fun c ->
                                                            let typeSuffix =
                                                                if c.IsNullable then " " + inOptionType else ""

                                                            let dtoValueExpr =
                                                                $"(^a: (member ``{c.Name.Value}``: {c.TypeInfo.FSharpTypeString}{typeSuffix}) dto)"

                                                            tempTableValueExpr
                                                                inOptionModule
                                                                c.IsNullable
                                                                c.TypeInfo
                                                                dtoValueExpr
                                                            + " |> box"
                                                        )
                                                ]
                                            "|]"
                                            $"|> fun fields -> ``{tt.FSharpName}``(InternalUseOnly.Value, fields)"
                                        ]
                            ]
                    ]

            yield! nominalTypeDef
            yield! nominalParamDtoDef
            ""
            ""
            "[<EditorBrowsable(EditorBrowsableState.Never)>]"
            $"type ``{className}_Executable`` (connStr: string, conn: SqlConnection, configureConn: SqlConnection -> unit, userConfigureCmd: SqlCommand -> unit, getSqlParams: unit -> SqlParameter [], tempTableData: seq<TempTableData>, tran: SqlTransaction) ="
            ""
            yield!
                indent [
                    "let configureCmd sqlParams (cmd: SqlCommand) ="
                    yield!
                        indent [
                            match executable with
                            | Choice1Of2 sp ->
                                "cmd.CommandType <- CommandType.StoredProcedure"
                                $"cmd.CommandText <- \"{sp.SchemaName}.{sp.Name}\""
                            | Choice2Of2 s ->
                                // Known limitation: SQL text containing F#'s raw-string delimiter (""") can make generated source invalid.
                                // This is not a deliberate design decision; we are leaving it as-is until users report a real case.
                                $"cmd.CommandText <- \"\"\"-- %s{s.GlobMatchOutput.Replace('\\', '/')}%s{Environment.NewLine}%s{s.Source.Split '\n' |> String.concat Environment.NewLine}\"\"\""
                            "cmd.Parameters.AddRange sqlParams"
                            "userConfigureCmd cmd"
                        ]
                    ""
                    match resultSet with
                    | None -> ()
                    | Some [ c ] when c.Name.IsNone || not rule.RecordIfSingleCol ->
                        "let initOrdinals = ignore<SqlDataReader>"
                        ""
                        "let getItem (reader: SqlDataReader) ="

                        yield!
                            indent [
                                if c.IsNullable then
                                    $"if reader.IsDBNull 0 then {outOptionNone} else reader.{c.TypeInfo.SqlDataReaderGetMethodName} 0 |> {outOptionSome}"
                                else
                                    $"reader.{c.TypeInfo.SqlDataReaderGetMethodName} 0"
                            ]

                        ""
                    | Some cols ->
                        for c in cols do
                            $"let mutable ``ordinal_{c.Name.Value}`` = 0"

                        ""
                        "let initOrdinals (reader: SqlDataReader) ="

                        yield!
                            indent [
                                for c in cols do
                                    $"``ordinal_{c.Name.Value}`` <- reader.GetOrdinal \"{c.StringEscapedName.Value}\""
                            ]

                        ""

                        $"let getItem (reader: SqlDataReader){getItemReturnTypeExpr} ="

                        yield!
                            indent [
                                for c in cols do
                                    if c.IsNullable then
                                        $"let ``{c.Name.Value}`` = if reader.IsDBNull ``ordinal_{c.Name.Value}`` then {outOptionNone} else reader.{c.TypeInfo.SqlDataReaderGetMethodName} ``ordinal_{c.Name.Value}`` |> {outOptionSome}"
                                    else
                                        $"let ``{c.Name.Value}`` = reader.{c.TypeInfo.SqlDataReaderGetMethodName} ``ordinal_{c.Name.Value}``"

                                if cols.Length > 100 then // Arbitrary amount for a big record
                                    "reader.IsClosed |> ignore  // Disable compiler optimization that causes stack overflow at runtime for large records"
                            ]

                        yield!
                            indent [
                                getItemRecordStart
                                yield!
                                    indent [
                                        for c in cols do
                                            $"``{getColName c}`` = ``{c.Name.Value}``"
                                    ]
                                getItemRecordEnd
                            ]

                        ""

                    if wrapResult then
                        yield! wrapResultDef

                    // Execute methods

                    let asyncOverTaskFor (taskMethodName: string) (asyncMethodName: string) = [
                        $"member this.{asyncMethodName}() ="
                        yield!
                            indent [
                                "async {"
                                yield!
                                    indent [
                                        "let! ct = Async.CancellationToken"
                                        $"return! this.{taskMethodName}(ct) |> Async.AwaitTask"
                                    ]
                                "}"
                            ]
                    ]

                    match resultSet with
                    | None ->
                        "member _.ExecuteAsync(?cancellationToken) ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                "executeNonQueryAsync connStr conn tran configureConn (configureCmd sqlParams) tempTableData (defaultArg cancellationToken CancellationToken.None)"
                                if wrapResult then
                                    "|> Task.map (wrapResultWithOutParams sqlParams)"
                            ]

                        ""
                        yield! asyncOverTaskFor "ExecuteAsync" "AsyncExecute"
                        ""
                        "member _.Execute() ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                "executeNonQuery connStr conn tran configureConn (configureCmd sqlParams) tempTableData"
                                if wrapResult then
                                    "|> wrapResultWithOutParams sqlParams"
                            ]

                    | Some _ ->
                        "member _.ExecuteAsync(?cancellationToken) ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                "executeQueryEagerAsync connStr conn tran configureConn (configureCmd sqlParams) initOrdinals getItem tempTableData (defaultArg cancellationToken CancellationToken.None)"
                                if wrapResult then
                                    "|> Task.map (wrapResultWithOutParams sqlParams)"
                            ]

                        ""
                        yield! asyncOverTaskFor "ExecuteAsync" "AsyncExecute"
                        ""
                        "member _.ExecuteAsyncWithSyncRead(?cancellationToken) ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                "executeQueryEagerAsyncWithSyncRead connStr conn tran configureConn (configureCmd sqlParams) initOrdinals getItem tempTableData (defaultArg cancellationToken CancellationToken.None)"
                                if wrapResult then
                                    "|> Task.map (wrapResultWithOutParams sqlParams)"
                            ]

                        ""
                        yield! asyncOverTaskFor "ExecuteAsyncWithSyncRead" "AsyncExecuteWithSyncRead"
                        ""
                        "member _.Execute() ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                "executeQueryEager connStr conn tran configureConn (configureCmd sqlParams) initOrdinals getItem tempTableData"
                                if wrapResult then
                                    "|> wrapResultWithOutParams sqlParams"
                            ]

                        ""
                        "member _.LazyExecuteAsync(?cancellationToken) ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                "executeQueryLazyAsync connStr conn tran configureConn (configureCmd sqlParams) initOrdinals getItem tempTableData (defaultArg cancellationToken CancellationToken.None)"
                            ]

                        ""
                        "member _.LazyExecuteAsyncWithSyncRead(?cancellationToken) ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                "executeQueryLazyAsyncWithSyncRead connStr conn tran configureConn (configureCmd sqlParams) initOrdinals getItem tempTableData (defaultArg cancellationToken CancellationToken.None)"
                            ]

                        ""
                        "member _.LazyExecute() ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                "executeQueryLazy connStr conn tran configureConn (configureCmd sqlParams) initOrdinals getItem tempTableData"
                            ]

                        ""
                        "member _.ExecuteSingleAsync(?cancellationToken) ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                $"""executeQuerySingleAsync{if rule.VoptionOut then "Voption" else ""} connStr conn tran configureConn (configureCmd sqlParams) initOrdinals getItem tempTableData (defaultArg cancellationToken CancellationToken.None)"""
                                if wrapResult then
                                    "|> Task.map (wrapResultWithOutParams sqlParams)"
                            ]

                        ""
                        yield! asyncOverTaskFor "ExecuteSingleAsync" "AsyncExecuteSingle"
                        ""
                        "member _.ExecuteSingle() ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                $"""executeQuerySingle{if rule.VoptionOut then "Voption" else ""} connStr conn tran configureConn (configureCmd sqlParams) initOrdinals getItem tempTableData"""
                                if wrapResult then
                                    "|> wrapResultWithOutParams sqlParams"
                            ]

                        ""
                        "/// Returns a value wrapping a SqlDataReader. The wrapper should be bound with 'use!' to ensure disposal of all resources managed by Facil for this query."
                        "member this.ExecuteReaderAsync(?cancellationToken) ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                "executeReaderAsync connStr conn tran configureConn (configureCmd sqlParams) tempTableData (defaultArg cancellationToken CancellationToken.None)"
                            ]

                        ""
                        "/// Returns a value wrapping a SqlDataReader. The wrapper should be bound with 'use!' to ensure disposal of all resources managed by Facil for this query."
                        yield! asyncOverTaskFor "ExecuteReaderAsync" "AsyncExecuteReader"
                        ""
                        "/// Returns a value wrapping a SqlDataReader. The wrapper should be bound with 'use' to ensure disposal of all resources managed by Facil for this query."
                        "member this.ExecuteReader() ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                "executeReader connStr conn tran configureConn (configureCmd sqlParams) tempTableData"
                            ]

                        ""
                        "/// Same as ExecuteReaderAsync, but uses CommandBehavior.SingleRow. Returns a value wrapping a SqlDataReader. The wrapper should be bound with 'use!' to ensure disposal of all resources managed by Facil for this query."
                        "member this.ExecuteReaderSingleAsync(?cancellationToken) ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                """executeReaderSingleAsync connStr conn tran configureConn (configureCmd sqlParams) tempTableData (defaultArg cancellationToken CancellationToken.None)"""
                            ]

                        ""
                        "/// Same as AsyncExecuteReader, but uses CommandBehavior.SingleRow. Returns a value wrapping a SqlDataReader. The wrapper should be bound with 'use!' to ensure disposal of all resources managed by Facil for this query."
                        yield! asyncOverTaskFor "ExecuteReaderSingleAsync" "AsyncExecuteReaderSingle"
                        ""
                        "/// Same as ExecuteReader, but uses CommandBehavior.SingleRow. Returns a value wrapping a SqlDataReader. The wrapper should be bound with 'use' to ensure disposal of all resources managed by Facil for this query."
                        "member this.ExecuteReaderSingle() ="

                        yield!
                            indent [
                                "let sqlParams = getSqlParams ()"
                                """executeReaderSingle connStr conn tran configureConn (configureCmd sqlParams) tempTableData"""
                            ]
                ]

            ""
            ""
            $"type ``{className}`` private (connStr: string, conn: SqlConnection, tran: SqlTransaction) ="
            ""
            yield!
                indent [
                    "[<EditorBrowsable(EditorBrowsableState.Never)>]"
                    "new() ="
                    yield!
                        indent [
                            "failwith \"This constructor is for aiding reflection and type constraints only\""
                            $"``{className}``(null, null, null)"
                        ]
                    ""
                    "[<EditorBrowsable(EditorBrowsableState.Never)>]"
                    "member val connStr = connStr"
                    ""
                    "[<EditorBrowsable(EditorBrowsableState.Never)>]"
                    "member val conn = conn"
                    ""
                    "[<EditorBrowsable(EditorBrowsableState.Never)>]"
                    "member val tran = tran"
                    ""
                    "[<EditorBrowsable(EditorBrowsableState.Never)>]"
                    "member val configureConn : SqlConnection -> unit = ignore with get, set"
                    ""
                    "[<EditorBrowsable(EditorBrowsableState.Never)>]"
                    "member val userConfigureCmd : SqlCommand -> unit = ignore with get, set"
                    ""

                    if not tempTables.IsEmpty then
                        "[<EditorBrowsable(EditorBrowsableState.Never)>]"
                        "member val userConfigureBulkCopy : SqlBulkCopy -> unit = ignore with get, set"
                        ""


                    "member this.ConfigureCommand(configureCommand: SqlCommand -> unit) ="
                    yield! indent [ "this.userConfigureCmd <- configureCommand"; "this" ]
                    ""

                    if not tempTables.IsEmpty then
                        "member this.ConfigureBulkCopy(configureBulkCopy: SqlBulkCopy -> unit) ="
                        yield! indent [ "this.userConfigureBulkCopy <- configureBulkCopy"; "this" ]
                        ""

                    // Static constructors

                    "static member WithConnection(connectionString, ?configureConnection: SqlConnection -> unit) ="
                    yield!
                        indent [
                            $"``{className}``(connectionString, null, null).ConfigureConnection(?configureConnection=configureConnection)"
                        ]
                    ""
                    $"static member WithConnection(connection, ?transaction) = ``{className}``(null, connection, defaultArg transaction null)"
                    ""
                    "member private this.ConfigureConnection(?configureConnection: SqlConnection -> unit) ="
                    yield!
                        indent [
                            "match configureConnection with"
                            "| None -> ()"
                            "| Some config -> this.configureConn <- config"
                            "this"
                        ]
                    ""

                    if not tempTables.IsEmpty then
                        "[<EditorBrowsable(EditorBrowsableState.Never)>]"
                        "member this.CreateTempTableData"

                        yield!
                            indent [
                                "("
                                yield!
                                    indent [
                                        yield!
                                            tempTables
                                            |> List.map (fun tt ->
                                                $"``{tt.FSharpName}``: seq<``{className}``.``{tt.FSharpName}``>"
                                            )
                                            |> List.mapAllExceptLast (fun s -> s + ",")
                                    ]
                                ") ="
                                "["
                                yield!
                                    indent [
                                        yield!
                                            tempTables
                                            |> List.collect (fun tt -> [
                                                "TempTableData"
                                                yield!
                                                    indent [
                                                        "("
                                                        yield!
                                                            indent [
                                                                $"\"{tt.Name}\","
                                                                "\"\"\""
                                                                yield! String.getDeindentedLines tt.Source
                                                                "\"\"\","
                                                                $"(``{tt.FSharpName}`` |> Seq.map (fun x -> x.Fields)),"
                                                                tt.Columns
                                                                |> List.map (fun c ->
                                                                    c.StringEscapedName
                                                                    |> Option.defaultWith (fun () ->
                                                                        failwith
                                                                            $"Temp table {tt.Name} contains an unnamed column"
                                                                    )
                                                                    |> sprintf "\"%s\""
                                                                )
                                                                |> String.concat "; "
                                                                |> sprintf "[| %s |],"

                                                                match
                                                                    tt.Columns
                                                                    |> List.filter (fun c ->
                                                                        c.TypeInfo.SqlDbType = SqlDbType.Json
                                                                    )
                                                                with
                                                                | [] -> ()
                                                                | jsonColumns ->
                                                                    jsonColumns
                                                                    |> List.choose _.StringEscapedName
                                                                    |> List.map (sprintf "\"%s\"")
                                                                    |> String.concat "; "
                                                                    |> sprintf "[| %s |],"

                                                                $"{tt.Columns.Length},"
                                                                "Action<_> this.userConfigureBulkCopy"
                                                            ]
                                                        ")"
                                                    ]
                                            ])
                                    ]
                                "]"

                            ]

                    // Parameter methods

                    //  - Individual params

                    "member this.WithParameters"
                    yield!
                        indent [
                            "("
                            yield!
                                indent [
                                    let tempTableParams =
                                        tempTables
                                        |> List.map (fun tt ->
                                            $"``{tt.FSharpName |> String.firstLower}``: seq<``{className}``.``{tt.FSharpName}``>"
                                        )

                                    let normalParams =
                                        parameters
                                        |> List.sortBy (fun p -> p.IsOutput)
                                        |> List.map (fun p ->
                                            match p.TypeInfo with
                                            | Scalar ti ->
                                                $"""{if p.IsOutput then "?" else ""}``{p.FSharpParamName}``: {ti.FSharpTypeString}{if p.FSharpDefaultValueString = Some "null" then
                                                                                                                                       $" {inOptionType}"
                                                                                                                                   else
                                                                                                                                       ""}"""
                                            | Table tt ->
                                                $"``{p.FSharpParamName}``: seq<TableTypes.``{tt.SchemaName}``.``{tt.Name}``>"
                                        )

                                    yield! tempTableParams @ normalParams |> List.mapAllExceptLast (fun s -> s + ",")
                                ]
                            ") ="
                        ]
                    yield!
                        indent [
                            "let getSqlParams () ="
                            yield!
                                indent [
                                    "[|"
                                    yield!
                                        indent [
                                            for p in parameters do
                                                let scalarParamValueExpr =
                                                    match p.FSharpDefaultValueString = Some "null", p.IsOutput with
                                                    | false, false -> $"``{p.FSharpParamName}``"
                                                    | true, false ->
                                                        $"{inOptionModule}.toDbNull ``{p.FSharpParamName}``"
                                                    | false, true ->
                                                        $"(``{p.FSharpParamName}`` |> Option.map box |> Option.defaultValue (box DBNull.Value))"
                                                    | true, true ->
                                                        $"(``{p.FSharpParamName}`` |> Option.map {inOptionModule}.toDbNull |> Option.defaultValue (box DBNull.Value))"

                                                match p.TypeInfo with
                                                | Scalar ti -> renderScalarSqlParameter p ti scalarParamValueExpr
                                                | Table tt ->
                                                    $"""SqlParameter("{p.Name}", SqlDbType.Structured, TypeName = "{tt.SchemaName}.{tt.Name}", Value = boxNullIfEmpty ``{p.FSharpParamName}``)"""

                                            if useRetVal then
                                                "SqlParameter(\"ReturnValue\", SqlDbType.Int, Direction = ParameterDirection.ReturnValue)"
                                        ]
                                    "|]"
                                ]
                            if not tempTables.IsEmpty then
                                "let tempTableData ="

                                yield!
                                    indent [
                                        "this.CreateTempTableData("
                                        yield!
                                            indent [
                                                yield!
                                                    tempTables
                                                    |> List.map (fun tt -> $"``{tt.FSharpName |> String.firstLower}``")
                                                    |> List.mapAllExceptLast (fun s -> s + ",")
                                            ]
                                        ")"
                                    ]
                            $"""``{className}_Executable``(this.connStr, this.conn, this.configureConn, this.userConfigureCmd, getSqlParams, {if tempTables.IsEmpty then "[]" else "tempTableData"}, this.tran)"""
                        ]
                    ""

                    //  - DTO params
                    let paramData =
                        match rule.ParamDto with
                        | Skip -> None
                        | Inline ->
                            {|
                                InputType = "^a"
                                GetScalarParamValueExpr =
                                    fun (p: Parameter) dtoName (ti: SqlTypeInfo) ->
                                        if p.FSharpDefaultValueString = Some "null" || p.IsOutput then
                                            $"{inOptionModule}.toDbNull (^a: (member ``%s{dtoName}``: %s{ti.FSharpTypeString} %s{inOptionType}) dto)"
                                        else
                                            $"(^a: (member ``%s{dtoName}``: %s{ti.FSharpTypeString}) dto)"
                                GetTableParamValueExpr =
                                    fun dtoName (tt: TableType) ->
                                        $"boxNullIfEmpty (^a: (member ``%s{dtoName}``: #seq<TableTypes.``%s{tt.SchemaName}``.``%s{tt.Name}``>) dto)"
                                GetCreateTempTableDataValueExpr =
                                    fun (tt: TempTable) ->
                                        $"(^a: (member ``{tt.FSharpName |> String.firstUpper}``: #seq<``{className}``.``{tt.FSharpName}``>) dto)"
                            |}
                            |> Some
                        | Nominal ->
                            {|
                                InputType = $"%s{className}_Params"
                                GetScalarParamValueExpr =
                                    fun (p: Parameter) dtoName (_ti: SqlTypeInfo) ->
                                        if p.FSharpDefaultValueString = Some "null" || p.IsOutput then
                                            $"{inOptionModule}.toDbNull dto.``%s{dtoName}``"
                                        else
                                            $"dto.``%s{dtoName}``"
                                GetTableParamValueExpr =
                                    fun dtoName (_tt: TableType) -> $"boxNullIfEmpty dto.``%s{dtoName}``"
                                GetCreateTempTableDataValueExpr =
                                    fun (tt: TempTable) -> $"dto.``{tt.FSharpName |> String.firstUpper}``"
                            |}
                            |> Some

                    match paramData with
                    | None -> ()
                    | Some paramData ->
                        $"member inline this.WithParameters(dto: %s{paramData.InputType}) ="

                        yield!
                            indent [
                                "let getSqlParams () ="
                                yield!
                                    indent [
                                        "[|"
                                        yield!
                                            indent [
                                                for p in parameters do
                                                    let dtoName =
                                                        rule
                                                        |> EffectiveProcedureOrScriptRule.getParam p.FSharpParamName
                                                        |> fun p -> p.DtoName
                                                        |> Option.defaultValue (p.FSharpParamName |> String.firstUpper)

                                                    match p.TypeInfo with
                                                    | Scalar ti ->
                                                        renderScalarSqlParameter
                                                            p
                                                            ti
                                                            (paramData.GetScalarParamValueExpr p dtoName ti)
                                                    | Table tt ->
                                                        $"""SqlParameter("{p.Name}", SqlDbType.Structured, TypeName = "{tt.SchemaName}.{tt.Name}", Value = {paramData.GetTableParamValueExpr dtoName tt})"""

                                                if useRetVal then
                                                    "SqlParameter(\"ReturnValue\", SqlDbType.Int, Direction = ParameterDirection.ReturnValue)"
                                            ]
                                        "|]"
                                    ]
                                if not tempTables.IsEmpty then
                                    "let tempTableData ="

                                    yield!
                                        indent [
                                            "this.CreateTempTableData("
                                            yield!
                                                indent [
                                                    yield!
                                                        tempTables
                                                        |> List.map paramData.GetCreateTempTableDataValueExpr
                                                        |> List.mapAllExceptLast (fun s -> s + ",")
                                                ]
                                            ")"
                                        ]
                                $"""``{className}_Executable``(this.connStr, this.conn, this.configureConn, this.userConfigureCmd, getSqlParams, {if tempTables.IsEmpty then "[]" else "tempTableData"}, this.tran)"""
                            ]

                ]
        ]


let private renderProcs (cfg: RuleSet) tableDtos (procs: StoredProcedure list) =
    if procs.IsEmpty then
        []
    else
        let psBySchemaName =
            procs |> List.sortBy (fun t -> t.Name) |> List.groupBy (fun t -> t.SchemaName)

        [
            "module Procedures ="
            for schemaName, sps in psBySchemaName do
                yield!
                    indent [
                        ""
                        ""
                        $"module ``{schemaName}`` ="
                        for sp in sps do
                            yield! indent (renderProcOrScript cfg tableDtos (Choice1Of2 sp))
                    ]
            ""
            ""
        ]


let private renderScripts (cfg: RuleSet) tableDtos (scripts: Script list) =

    let rec renderModuleForPath (scriptWithRemainingPathSegments: (Script * string list) list) =
        let renderHere =
            scriptWithRemainingPathSegments
            |> List.choose (fun (s, segments) ->
                match segments with
                | [] -> Some s
                | _ -> None
            )
            |> List.sortBy (fun s -> s.NameWithoutExtension.ToLowerInvariant())

        [
            for script in renderHere do
                yield! indent (renderProcOrScript cfg tableDtos (Choice2Of2 script))

            yield!
                scriptWithRemainingPathSegments
                |> List.choose (fun (s, segments) ->
                    match segments with
                    | [] -> None
                    | hd :: tl -> Some(hd, (s, tl))
                )
                |> List.groupBy fst
                |> List.map (fun (hd, xs) -> hd, xs |> List.map snd)
                |> List.collect (fun (hd, remaining) -> [
                    ""
                    ""
                    $"module ``{hd}`` ="
                    yield! indent [ yield! renderModuleForPath remaining ]
                ])
                |> indent
        ]


    if scripts.IsEmpty then
        []
    else
        [
            "module Scripts ="
            yield! scripts |> List.map (fun s -> s, s.RelativePathSegments) |> renderModuleForPath
        ]


type private ManifestFacil = {
    assemblyVersion: string
    assemblyHash: string
}

type private ManifestConfig = {
    path: string
    configsHash: string
    rulesetsHash: string
}

type private ManifestScript = { path: string; hash: string }

type private Manifest = {
    facil: ManifestFacil
    config: ManifestConfig
    scripts: ManifestScript list
}

let private manifestJsonOptions =
    let options =
        JsonSerializerOptions(WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping)

    options.Converters.Add(System.Text.Json.Serialization.JsonFSharpConverter())
    options


let getFacilVersion () =
    Reflection.Assembly
        .GetEntryAssembly()
        .GetCustomAttributes(typeof<Reflection.AssemblyInformationalVersionAttribute>, true)
    |> Array.map unbox<Reflection.AssemblyInformationalVersionAttribute>
    |> Array.head
    |> _.InformationalVersion

let renderManifestHeader version assemblyHash yamlFileName configsHash rulesetsHash (scripts: (string * string) list) =
    let manifest = {
        facil = {
            assemblyVersion = version
            assemblyHash = assemblyHash
        }
        config = {
            path = yamlFileName
            configsHash = configsHash
            rulesetsHash = rulesetsHash
        }
        scripts = scripts |> List.map (fun (path, hash) -> { path = path; hash = hash })
    }

    let jsonLines =
        JsonSerializer
            .Serialize(manifest, manifestJsonOptions)
            .ReplaceLineEndings("\n")
            .Split("\n")

    [
        "// Edit or remove any part of this header to force regeneration."
        "// Manifest:"
        "(*"
        yield! jsonLines
        "*)"
    ]


let renderDocument (cfg: RuleSet) (headerLines: string list) (everything: Everything) =
    let generatedCodeAttribute =
        $"[<System.CodeDom.Compiler.GeneratedCode(\"Facil\", \"{(getFacilVersion ())}\")>]"

    // Namespaces can't have attributes, so namespace output puts the attribute on each top-level declaration instead.
    let isNamespace =
        cfg.NamespaceOrModuleDeclaration.Split([| ' '; '\t' |], StringSplitOptions.RemoveEmptyEntries)
        |> Array.tryHead
        |> (=) (Some "namespace")

    let withTopLevelAttribute (lines: string list) =
        if isNamespace && not lines.IsEmpty then
            generatedCodeAttribute :: lines
        else
            lines

    [
        yield! headerLines
        ""
        if not isNamespace then
            generatedCodeAttribute
        cfg.NamespaceOrModuleDeclaration
        ""
        "#nowarn \"49\""
        "#nowarn \"3261\""
        ""
        "open System"
        "open System.ComponentModel"
        "open System.Data"
        "open System.Threading"
        "open Microsoft.Data.SqlClient"
        "open Microsoft.Data.SqlClient.Server"
        "open Facil.Runtime.CSharp"
        "open Facil.Runtime.GeneratedCodeUtils"
        ""
        ""
        match cfg.Prelude with
        | None -> ()
        | Some lines ->
            yield! lines
            ""
            ""
        // A static member rather than a top-level value, which namespaces can't contain
        yield!
            withTopLevelAttribute [
                "[<EditorBrowsable(EditorBrowsableState.Never)>]"
                "type InternalUseOnly ="
                "  private"
                "  | InternalUseOnly"
                ""
                "  [<EditorBrowsable(EditorBrowsableState.Never)>]"
                "  static member Value = InternalUseOnly"
            ]
        ""
        ""
        yield! renderTableDtos cfg everything.TableDtos |> withTopLevelAttribute
        yield! renderTableTypes cfg everything.TableTypes |> withTopLevelAttribute
        yield!
            renderProcs cfg everything.TableDtos everything.StoredProcedures
            |> withTopLevelAttribute
        yield!
            renderScripts cfg everything.TableDtos everything.Scripts
            |> withTopLevelAttribute
    ]
    |> List.map (fun s -> if String.IsNullOrWhiteSpace s then "" else s)
