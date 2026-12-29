CREATE PROCEDURE [dbo].[ProcWithJsonFromTvp]
  @params dbo.JsonTableType READONLY
AS

SELECT * FROM @params
