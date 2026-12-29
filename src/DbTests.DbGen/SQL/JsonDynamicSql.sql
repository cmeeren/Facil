DECLARE @sql NVARCHAR(MAX) = N'SELECT [json] = @json, [isObject] = ISJSON(CAST(@json AS NVARCHAR(MAX)), OBJECT)'
EXEC sp_executesql @sql, N'@json JSON', @json
