CREATE PROCEDURE [dbo].[ProcWithVectorOut]
  @unchanged VECTOR(3) OUTPUT,
  @setToNull VECTOR(3) OUTPUT,
  @setToValue VECTOR(3) = NULL OUTPUT
AS

SET @setToNull = NULL
SET @setToValue = '[1,2,3]'
