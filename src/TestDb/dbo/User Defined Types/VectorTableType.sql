CREATE TYPE [dbo].[VectorTableType] AS TABLE
(
  [key] INT NOT NULL,
  [vector] VECTOR(3) NOT NULL,
  [nullableVector] VECTOR(3) NULL
)
