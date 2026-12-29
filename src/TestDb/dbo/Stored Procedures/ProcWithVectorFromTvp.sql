CREATE PROCEDURE [dbo].[ProcWithVectorFromTvp]
  @params dbo.VectorTableType READONLY
AS

SELECT * FROM @params
