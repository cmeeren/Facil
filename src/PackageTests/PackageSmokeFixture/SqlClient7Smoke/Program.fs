module Program

open System


[<EntryPoint>]
let main _ =
    let json = """{"text":"æ–🎉"}"""
    let rows = [ json, None; "{}", Some json; "[]", None ]

    let result =
        DbGen.Scripts.JsonSmoke
            .WithConnection(Environment.GetEnvironmentVariable "connectionString" |> nonNull)
            .WithParameters(
                parameter = json,
                rows = [
                    for json, nullableJson in rows ->
                        DbGen.Scripts.JsonSmoke.rows.create (json = json, nullableJson = nullableJson)
                ]
            )
            .ExecuteAsync()
            .Result

    let actual = set [ for row in result -> row.Json, row.NullableJson, row.Parameter ]

    let expected =
        set [ for json', nullableJson in rows -> json', nullableJson, Some json ]

    if actual = expected then
        0
    else
        eprintfn $"Expected %A{expected}, got %A{actual}"
        1
