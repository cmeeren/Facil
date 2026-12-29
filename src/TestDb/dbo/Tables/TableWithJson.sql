CREATE TABLE [dbo].[TableWithJson]
(
  [key] INT NOT NULL PRIMARY KEY,
  [json] JSON NOT NULL,
  [nullableJson] JSON NULL,
  [name] NVARCHAR(50) NOT NULL
)
