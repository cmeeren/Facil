CREATE TABLE #JsonTempTable
(
  [Json] JSON NOT NULL,
  [NullableJson] JSON NULL,
  [Name] NVARCHAR(50) NOT NULL DEFAULT 'default'
)
