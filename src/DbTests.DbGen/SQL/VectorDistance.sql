SELECT
  [distance] = VECTOR_DISTANCE('euclidean', @vector, CAST('[1,2,3]' AS VECTOR(3)))
