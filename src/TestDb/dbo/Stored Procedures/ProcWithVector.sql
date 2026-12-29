CREATE PROCEDURE [dbo].[ProcWithVector]
  @vector VECTOR(3),
  @nullableVector VECTOR(3) = NULL
AS

SELECT
  [vector] = @vector,
  [nullableVector] = @nullableVector
