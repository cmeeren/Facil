DECLARE @distance FLOAT = VECTOR_DISTANCE('euclidean', @vector, @vector)

DECLARE @sql NVARCHAR(MAX) = N'SELECT [vector] = @vector, [distance] = @distance'

-- Verifies that Facil passes a non-NULL value at build time
IF @vector IS NOT NULL
  SET @sql += N', [onlyIfNotNull] = 1'

EXEC sp_executesql @sql, N'@vector VECTOR(3), @distance FLOAT', @vector, @distance
