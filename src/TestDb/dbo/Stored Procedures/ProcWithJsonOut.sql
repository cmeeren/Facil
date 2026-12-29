CREATE PROCEDURE [dbo].[ProcWithJsonOut]
  @unchanged JSON OUTPUT,
  @setToNull JSON OUTPUT,
  @setToValue JSON = NULL OUTPUT
AS

SET @setToNull = NULL
SET @setToValue = N'{"text":"æ–🎉"}'
