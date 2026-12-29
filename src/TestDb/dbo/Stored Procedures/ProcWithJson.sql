CREATE PROCEDURE [dbo].[ProcWithJson]
  @json JSON,
  @nullableJson JSON = NULL
AS

SELECT
  [json] = @json,
  [nullableJson] = @nullableJson
