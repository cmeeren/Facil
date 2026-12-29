CREATE TYPE [dbo].[JsonTableType] AS TABLE
(
  [json] JSON NOT NULL,
  [nullableJson] JSON NULL,
  [name] NVARCHAR(50) NOT NULL
)
