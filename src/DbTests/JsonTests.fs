module JsonTests

open System
open Expecto
open Microsoft.Data.SqlClient
open Swensen.Unquote


// Non-ASCII text is garbled if sent or read using the wrong type
let private json = """{"text":"æ–🎉"}"""


let private otherJson = """["æ–🎉"]"""


[<Tests>]
let tests =
    testList "JSON tests" [


        testCase "Table DTO exposes JSON columns as strings"
        <| fun () ->
            let dto: DbGen.TableDtos.dbo.TableWithJson = {
                Key = 1
                Json = json
                NullableJson = Some otherJson
                Name = "a"
            }

            test <@ dto.Json = json @>
            test <@ dto.NullableJson = Some otherJson @>


        testList (nameof DbGen.Procedures.dbo.ProcWithJson) [
            yield!
                allExecuteMethodsAsSingle<DbGen.Procedures.dbo.ProcWithJson_Executable, _>
                |> List.map (fun (name, exec) ->
                    testCase name
                    <| fun () ->
                        let res =
                            DbGen.Procedures.dbo.ProcWithJson
                                .WithConnection(Config.connStr)
                                .WithParameters(json = json, nullableJson = None)
                            |> exec

                        test <@ res.Value.json = Some json @>
                        test <@ res.Value.nullableJson = None @>
                )
        ]


        testList (nameof DbGen.Procedures.dbo.ProcWithJsonOut) [
            yield!
                allNonResultExecuteMethods<DbGen.Procedures.dbo.ProcWithJsonOut_Executable, _>
                |> List.map (fun (name, exec) ->
                    testCase name
                    <| fun () ->
                        let res =
                            DbGen.Procedures.dbo.ProcWithJsonOut
                                .WithConnection(Config.connStr)
                                .WithParameters(unchanged = otherJson, setToNull = json)
                            |> exec

                        test <@ res.Out.unchanged = Some otherJson @>
                        test <@ res.Out.setToNull = None @>
                        test <@ res.Out.setToValue = Some json @>
                )
        ]


        testList (nameof DbGen.Procedures.dbo.ProcWithJsonFromTvp) [
            yield!
                allSeqExecuteMethods<DbGen.Procedures.dbo.ProcWithJsonFromTvp_Executable, _>
                |> List.map (fun (name, exec) ->
                    testCase name
                    <| fun () ->
                        let res =
                            DbGen.Procedures.dbo.ProcWithJsonFromTvp
                                .WithConnection(Config.connStr)
                                .WithParameters(
                                    ``params`` = [
                                        DbGen.TableTypes.dbo.JsonTableType.create (
                                            json = json,
                                            nullableJson = None,
                                            name = "a"
                                        )
                                        DbGen.TableTypes.dbo.JsonTableType.create (
                                            json = "{}",
                                            nullableJson = Some otherJson,
                                            name = "b"
                                        )
                                    ]
                                )
                            |> exec

                        let rows =
                            res
                            |> Seq.map (fun r -> r.json, r.nullableJson, r.name)
                            |> Seq.toList
                            |> List.sortBy (fun (_, _, name) -> name)

                        test <@ rows = [ json, None, "a"; "{}", Some otherJson, "b" ] @>
                )
        ]


        testList (nameof DbGen.Scripts.JsonDynamicSql) [
            yield!
                allExecuteMethodsAsSingle<DbGen.Scripts.JsonDynamicSql_Executable, _>
                |> List.map (fun (name, exec) ->
                    testCase name
                    <| fun () ->
                        let res =
                            DbGen.Scripts.JsonDynamicSql
                                .WithConnection(Config.connStr)
                                .WithParameters(json = json)
                            |> exec

                        test <@ res.Value.json = Some json @>
                        test <@ res.Value.isObject = Some 1 @>
                )
        ]


        testCase "Script parameters are sent as JSON, not text"
        <| fun () ->
            let res =
                DbGen.Scripts.JsonParamWithoutConversion
                    .WithConnection(Config.connStr)
                    .WithParameters(json = json)
                    .ExecuteSingle()

            test <@ res.Value.coalesced = Some json @>
            test <@ res.Value.nested |> Option.map _.Replace(" ", "") = Some $"""{{"a":{json}}}""" @>


        testCase "Temp table with JSON handles identity, rowversion, and default values like SqlBulkCopy"
        <| fun () ->
            let largeText = String.replicate 500 "a"

            // The order of identity values is only at risk with many large rows
            let input = [
                for i in 1..1000 ->
                    $"""[%i{i},"%s{largeText}"]""",
                    (if i % 2 = 0 then Some json else None),
                    (if i % 2 = 0 then Some i else None),
                    Guid.NewGuid()
            ]

            let res =
                DbGen.Scripts.JsonTempTableWithSpecialColumns
                    .WithConnection(Config.connStr)
                    .WithParameters(
                        jsonTempTableWithSpecialColumns = [
                            for json, jsonWithDefault, withDefault, notNullWithDefault in input ->
                                DbGen.Scripts.JsonTempTableWithSpecialColumns.JsonTempTableWithSpecialColumns.create (
                                    id = 1,
                                    json = Some json,
                                    jsonWithDefault = jsonWithDefault,
                                    withDefault = withDefault,
                                    notNullWithDefault = notNullWithDefault,
                                    rowVersion = Array.zeroCreate 8
                                )
                        ]
                    )
                    .Execute()
                |> Seq.sortBy _.Id
                |> Seq.toList

            let expected =
                input
                |> List.mapi (fun i (json, jsonWithDefault, withDefault, notNullWithDefault) ->
                    10 + i,
                    Some json,
                    Some(jsonWithDefault |> Option.defaultValue "{}"),
                    Some(withDefault |> Option.defaultValue 5),
                    notNullWithDefault
                )

            let actual =
                res
                |> List.map (fun r -> r.Id, r.Json, r.JsonWithDefault, r.WithDefault, r.NotNullWithDefault)

            test <@ actual = expected @>


        testList (nameof DbGen.Scripts.JsonTempTable) [
            yield!
                allSeqExecuteMethods<DbGen.Scripts.JsonTempTable_Executable, _>
                |> List.map (fun (name, exec) ->
                    testCase name
                    <| fun () ->
                        let create =
                            fun (json, nullableJson, name) ->
                                DbGen.Scripts.JsonTempTable.JsonTempTable.create (
                                    json = json,
                                    nullableJson = nullableJson,
                                    name = name
                                )

                        // Rows after a NULL are important; see the comment on loading JSON columns in the runtime
                        let input = [ json, None, "a"; "{}", Some otherJson, "b"; "[]", None, "c" ]

                        let res =
                            DbGen.Scripts.JsonTempTable
                                .WithConnection(Config.connStr)
                                .WithParameters(jsonTempTable = List.map create input)
                            |> exec

                        let rows =
                            res
                            |> Seq.map (fun r -> r.Json, r.NullableJson, r.Name)
                            |> Seq.toList
                            |> List.sortBy (fun (_, _, name) -> name)

                        test <@ rows = input @>
                )
        ]


        testList "Temp table respects bulk copy column mappings" [
            for mapByName in [ true; false ] do
                testCase $"mapByName = %b{mapByName}"
                <| fun () ->
                    let mutable destination = ""
                    let mutable rowsCopied = 0L

                    let res =
                        DbGen.Scripts.JsonTempTable
                            .WithConnection(Config.connStr)
                            .ConfigureBulkCopy(fun bc ->
                                destination <- bc.DestinationTableName
                                bc.NotifyAfter <- 1
                                bc.SqlRowsCopied.Add(fun e -> rowsCopied <- e.RowsCopied)

                                if mapByName then
                                    bc.ColumnMappings.Add("NullableJson", "[Json]") |> ignore
                                    bc.ColumnMappings.Add("Json", "NullableJson") |> ignore
                                else
                                    bc.ColumnMappings.Add(1, 0) |> ignore
                                    bc.ColumnMappings.Add(0, 1) |> ignore
                            )
                            .WithParameters(
                                jsonTempTable = [
                                    DbGen.Scripts.JsonTempTable.JsonTempTable.create (
                                        json = json,
                                        nullableJson = Some otherJson,
                                        name = "not mapped"
                                    )
                                ]
                            )
                            .ExecuteSingle()

                    test <@ res.Value.Json = otherJson @>
                    test <@ res.Value.NullableJson = Some json @>
                    test <@ res.Value.Name = "default" @>

                    let destination = destination
                    let rowsCopied = rowsCopied
                    test <@ destination = "#JsonTempTable" @>
                    test <@ rowsCopied = 1L @>
        ]


        testCase "Temp tables can be reloaded on the same connection after success and failure"
        <| fun () ->
            use conn = new SqlConnection(Config.connStr)
            conn.Open()

            let execute json =
                DbGen.Scripts.JsonTempTable
                    .WithConnection(conn)
                    .WithParameters(
                        jsonTempTable = [
                            DbGen.Scripts.JsonTempTable.JsonTempTable.create (
                                json = json,
                                nullableJson = None,
                                name = "a"
                            )
                        ]
                    )
                    .Execute()
                |> Seq.map _.Json
                |> Seq.toList

            test <@ execute json = [ json ] @>
            raises<SqlException> <@ execute "not JSON" @>
            test <@ execute otherJson = [ otherJson ] @>


        testCase "Can roundtrip JSON using table scripts"
        <| fun () ->
            use conn = new SqlConnection(Config.connStr)
            conn.Open()
            use tran = conn.BeginTransaction()

            let get key =
                DbGen.Scripts.TableWithJson_ById
                    .WithConnection(conn, tran)
                    .WithParameters(key)
                    .ExecuteSingle()
                |> Option.map (fun (x: DbGen.TableDtos.dbo.TableWithJson) -> x.Json, x.NullableJson, x.Name)

            DbGen.Scripts.TableWithJson_Insert
                .WithConnection(conn, tran)
                .WithParameters(key = 1, json = json, nullableJson = Some otherJson, name = "a")
                .Execute()
            |> ignore<int>

            test <@ get 1 = Some(json, Some otherJson, "a") @>

            DbGen.Scripts.TableWithJson_Update
                .WithConnection(conn, tran)
                .WithParameters(key = 1, json = otherJson, nullableJson = None, name = "b")
                .Execute()
            |> ignore<int>

            test <@ get 1 = Some(otherJson, None, "b") @>

            DbGen.Scripts.TableWithJson_Merge
                .WithConnection(conn, tran)
                .WithParameters(key = 1, json = json, nullableJson = Some "{}", name = "c")
                .Execute()
            |> ignore<int>

            test <@ get 1 = Some(json, Some "{}", "c") @>


        testCase "Can roundtrip JSON using batch table scripts"
        <| fun () ->
            use conn = new SqlConnection(Config.connStr)
            conn.Open()
            use tran = conn.BeginTransaction()

            let get key =
                DbGen.Scripts.TableWithJson_ById
                    .WithConnection(conn, tran)
                    .WithParameters(key)
                    .ExecuteSingle()
                |> Option.map (fun (x: DbGen.TableDtos.dbo.TableWithJson) -> x.Json, x.NullableJson)

            DbGen.Scripts.TableWithJson_InsertBatch
                .WithConnection(conn, tran)
                .WithParameters(
                    [
                        DbGen.Scripts.TableWithJson_InsertBatch.args.create (1, json, None, "a")
                        DbGen.Scripts.TableWithJson_InsertBatch.args.create (2, otherJson, Some json, "b")
                    ]
                )
                .Execute()
            |> ignore<int>

            test <@ get 1 = Some(json, None) @>
            test <@ get 2 = Some(otherJson, Some json) @>

            DbGen.Scripts.TableWithJson_UpdateBatch
                .WithConnection(conn, tran)
                .WithParameters(
                    [
                        DbGen.Scripts.TableWithJson_UpdateBatch.args.create (1, otherJson, None, "a")
                        DbGen.Scripts.TableWithJson_UpdateBatch.args.create (2, json, Some otherJson, "b")
                    ]
                )
                .Execute()
            |> ignore<int>

            test <@ get 1 = Some(otherJson, None) @>
            test <@ get 2 = Some(json, Some otherJson) @>

            DbGen.Scripts.TableWithJson_MergeBatch
                .WithConnection(conn, tran)
                .WithParameters(
                    [
                        DbGen.Scripts.TableWithJson_MergeBatch.args.create (2, otherJson, None, "b")
                        DbGen.Scripts.TableWithJson_MergeBatch.args.create (3, json, Some json, "c")
                    ]
                )
                .Execute()
            |> ignore<int>

            test <@ get 2 = Some(otherJson, None) @>
            test <@ get 3 = Some(json, Some json) @>
    ]
