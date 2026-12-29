CREATE TABLE [dbo].[TableWithVector]
(
  [key] INT NOT NULL PRIMARY KEY,
  [vector] VECTOR(3) NOT NULL,
  [nullableVector] VECTOR(3) NULL
)
