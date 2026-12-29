SELECT
  [coalesced] = ISNULL(@json, CAST('{}' AS JSON)),
  [nested] = JSON_OBJECT('a': @json)
