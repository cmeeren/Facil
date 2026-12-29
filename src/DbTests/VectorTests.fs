module VectorTests

open System.Globalization
open System.Threading
open Expecto
open Microsoft.Data.SqlClient
open Swensen.Unquote


// Values that are only preserved if converted without losing precision
let private vector = [| 0.1f; -1.17549435e-38f; 3.40282347e38f |]


let private otherVector = [| 1.f; 16777217.f; 0.33333334f |]


let private rows = [ 1, vector, None; 2, otherVector, Some vector; 3, vector, None ]


[<Tests>]
let tests =
    testList "Vector tests" [


        testCase "Table DTO exposes vector columns as arrays"
        <| fun () ->
            let dto: DbGen.TableDtos.dbo.TableWithVector = {
                Key = 1
                Vector = vector
                NullableVector = Some otherVector
            }

            test <@ dto.Vector = vector @>
            test <@ dto.NullableVector = Some otherVector @>


        testList (nameof DbGen.Procedures.dbo.ProcWithVector) [
            yield!
                allExecuteMethodsAsSingle<DbGen.Procedures.dbo.ProcWithVector_Executable, _>
                |> List.map (fun (name, exec) ->
                    testCase name
                    <| fun () ->
                        let res =
                            DbGen.Procedures.dbo.ProcWithVector
                                .WithConnection(Config.connStr)
                                .WithParameters(vector = vector, nullableVector = None)
                            |> exec

                        test <@ res.Value.vector = Some vector @>
                        test <@ res.Value.nullableVector = None @>
                )
        ]


        testList (nameof DbGen.Procedures.dbo.ProcWithVectorOut) [
            yield!
                allNonResultExecuteMethods<DbGen.Procedures.dbo.ProcWithVectorOut_Executable, _>
                |> List.map (fun (name, exec) ->
                    testCase name
                    <| fun () ->
                        let res =
                            DbGen.Procedures.dbo.ProcWithVectorOut
                                .WithConnection(Config.connStr)
                                .WithParameters(unchanged = otherVector, setToNull = vector)
                            |> exec

                        test <@ res.Out.unchanged = Some otherVector @>
                        test <@ res.Out.setToNull = None @>
                        test <@ res.Out.setToValue = Some [| 1.f; 2.f; 3.f |] @>
                )
        ]


        testList (nameof DbGen.Procedures.dbo.ProcWithVectorFromTvp) [
            yield!
                allSeqExecuteMethods<DbGen.Procedures.dbo.ProcWithVectorFromTvp_Executable, _>
                |> List.map (fun (name, exec) ->
                    testCase name
                    <| fun () ->
                        let res =
                            DbGen.Procedures.dbo.ProcWithVectorFromTvp
                                .WithConnection(Config.connStr)
                                .WithParameters(
                                    ``params`` = [
                                        for key, vector, nullableVector in rows ->
                                            DbGen.TableTypes.dbo.VectorTableType.create (
                                                key = key,
                                                vector = vector,
                                                nullableVector = nullableVector
                                            )
                                    ]
                                )
                            |> exec

                        let actual =
                            res
                            |> Seq.map (fun r -> r.Key, r.Vector, r.NullableVector)
                            |> Seq.toList
                            |> List.sortBy (fun (key, _, _) -> key)

                        test <@ actual = rows @>
                )
        ]


        testList (nameof DbGen.Scripts.VectorTempTable) [
            yield!
                allSeqExecuteMethods<DbGen.Scripts.VectorTempTable_Executable, _>
                |> List.map (fun (name, exec) ->
                    testCase name
                    <| fun () ->
                        let res =
                            DbGen.Scripts.VectorTempTable
                                .WithConnection(Config.connStr)
                                .WithParameters(
                                    vectorTempTable = [
                                        for key, vector, nullableVector in rows ->
                                            DbGen.Scripts.VectorTempTable.VectorTempTable.create (
                                                key = key,
                                                vector = vector,
                                                nullableVector = nullableVector
                                            )
                                    ]
                                )
                            |> exec

                        let actual =
                            res
                            |> Seq.map (fun r -> r.Key, r.Vector, r.NullableVector)
                            |> Seq.toList
                            |> List.sortBy (fun (key, _, _) -> key)

                        test <@ actual = rows @>
                )
        ]


        testList (nameof DbGen.Scripts.VectorDynamicSql) [
            yield!
                allExecuteMethodsAsSingle<DbGen.Scripts.VectorDynamicSql_Executable, _>
                |> List.map (fun (name, exec) ->
                    testCase name
                    <| fun () ->
                        let res =
                            DbGen.Scripts.VectorDynamicSql
                                .WithConnection(Config.connStr)
                                .WithParameters(vector = vector)
                            |> exec

                        test <@ res.Value.vector = Some vector @>
                        test <@ res.Value.distance = Some 0. @>
                        test <@ res.Value.onlyIfNotNull = 1 @>
                )
        ]


        testCase "Can use vector functions"
        <| fun () ->
            let res =
                DbGen.Scripts.VectorDistance
                    .WithConnection(Config.connStr)
                    .WithParameters(vector = [| 1.f; 2.f; 5.f |])
                    .ExecuteSingle()

            test <@ res = Some(Some 2.) @>


        testCase "Can use nullable vector parameters as optional filters"
        <| fun () ->
            let execute vector =
                DbGen.Scripts.VectorOptionalFilter
                    .WithConnection(Config.connStr)
                    .WithParameters(vector = vector)
                    .Execute()
                |> Seq.toList

            test <@ execute (Some [| 1.f; 2.f; 3.f |]) = [ 1 ] @>
            test <@ execute None |> List.sort = [ 1; 2 ] @>


        testCase "Table-valued parameters don't depend on the current culture"
        <| fun () ->
            let originalCulture = Thread.CurrentThread.CurrentCulture

            try
                Thread.CurrentThread.CurrentCulture <- CultureInfo "nb-NO"

                let res =
                    DbGen.Procedures.dbo.ProcWithVectorFromTvp
                        .WithConnection(Config.connStr)
                        .WithParameters(
                            [
                                DbGen.TableTypes.dbo.VectorTableType.create (
                                    key = 1,
                                    vector = vector,
                                    nullableVector = None
                                )
                            ]
                        )
                        .ExecuteSingle()

                test <@ res.Value.Vector = vector @>
            finally
                Thread.CurrentThread.CurrentCulture <- originalCulture


        testCase "Can roundtrip vectors using table scripts"
        <| fun () ->
            use conn = new SqlConnection(Config.connStr)
            conn.Open()
            use tran = conn.BeginTransaction()

            let get key =
                DbGen.Scripts.TableWithVector_ById
                    .WithConnection(conn, tran)
                    .WithParameters(key)
                    .ExecuteSingle()
                |> Option.map (fun (x: DbGen.TableDtos.dbo.TableWithVector) -> x.Vector, x.NullableVector)

            DbGen.Scripts.TableWithVector_Insert
                .WithConnection(conn, tran)
                .WithParameters(key = 1, vector = vector, nullableVector = Some otherVector)
                .Execute()
            |> ignore<int>

            test <@ get 1 = Some(vector, Some otherVector) @>

            DbGen.Scripts.TableWithVector_Update
                .WithConnection(conn, tran)
                .WithParameters(key = 1, vector = otherVector, nullableVector = None)
                .Execute()
            |> ignore<int>

            test <@ get 1 = Some(otherVector, None) @>

            DbGen.Scripts.TableWithVector_Merge
                .WithConnection(conn, tran)
                .WithParameters(key = 1, vector = vector, nullableVector = Some vector)
                .Execute()
            |> ignore<int>

            test <@ get 1 = Some(vector, Some vector) @>


        testCase "Can roundtrip vectors using batch table scripts"
        <| fun () ->
            use conn = new SqlConnection(Config.connStr)
            conn.Open()
            use tran = conn.BeginTransaction()

            let get key =
                DbGen.Scripts.TableWithVector_ById
                    .WithConnection(conn, tran)
                    .WithParameters(key)
                    .ExecuteSingle()
                |> Option.map (fun (x: DbGen.TableDtos.dbo.TableWithVector) -> x.Vector, x.NullableVector)

            DbGen.Scripts.TableWithVector_InsertBatch
                .WithConnection(conn, tran)
                .WithParameters(
                    [
                        DbGen.Scripts.TableWithVector_InsertBatch.args.create (1, vector, None)
                        DbGen.Scripts.TableWithVector_InsertBatch.args.create (2, otherVector, Some vector)
                    ]
                )
                .Execute()
            |> ignore<int>

            test <@ get 1 = Some(vector, None) @>
            test <@ get 2 = Some(otherVector, Some vector) @>

            DbGen.Scripts.TableWithVector_UpdateBatch
                .WithConnection(conn, tran)
                .WithParameters(
                    [
                        DbGen.Scripts.TableWithVector_UpdateBatch.args.create (1, otherVector, Some vector)
                    ]
                )
                .Execute()
            |> ignore<int>

            test <@ get 1 = Some(otherVector, Some vector) @>

            DbGen.Scripts.TableWithVector_MergeBatch
                .WithConnection(conn, tran)
                .WithParameters(
                    [
                        DbGen.Scripts.TableWithVector_MergeBatch.args.create (2, vector, None)
                        DbGen.Scripts.TableWithVector_MergeBatch.args.create (3, otherVector, Some otherVector)
                    ]
                )
                .Execute()
            |> ignore<int>

            test <@ get 2 = Some(vector, None) @>
            test <@ get 3 = Some(otherVector, Some otherVector) @>
    ]
