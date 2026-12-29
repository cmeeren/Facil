SELECT
  [value] = v.[value]
FROM
  (VALUES (1, CAST('[1,2,3]' AS VECTOR(3))), (2, CAST('[1,2,9]' AS VECTOR(3)))) v ([value], [vector])
WHERE
  @vector IS NULL OR VECTOR_DISTANCE('euclidean', @vector, v.[vector]) < 1
