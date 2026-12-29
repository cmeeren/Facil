Release notes
==============

### 4.0.0 (2026-12-29)

#### Breaking changes

* The minimum version of Microsoft.Data.SqlClient is now 6.1.8, up from 5.2.2, which is no longer supported by Microsoft.
  Projects that reference an older version directly must update it; otherwise they still build, with warning NU1605, but
  fail at runtime. SqlClient 6 doesn't support .NET 6 and .NET 7, where projects also build but fail at runtime. See the
  SqlClient release notes for [6.0](https://github.com/dotnet/SqlClient/blob/main/release-notes/6.0/6.0.0.md) and
  [6.1](https://github.com/dotnet/SqlClient/blob/main/release-notes/6.1/6.1.0.md).
* Table DTOs and table scripts now include `json` columns, which were previously ignored with a warning. Skip them if
  you don't want them.
* `vector` columns and parameters are now `float32 []`. Previously, result columns, temp table columns and script
  parameters were `string`, and table DTO columns, table type columns and procedure parameters were `byte []`.

#### Added

* Generated code now supports SQL Server `json` columns and parameters as `string`, including in table DTOs, table
  scripts, table types, temp tables and output parameters. See the
  [README](README.md#how-do-i-use-the-sql-server-json-type).
* Generated code now supports SQL Server `vector` columns and parameters as `float32 []` in the same places. See the
  [README](README.md#how-do-i-use-the-sql-server-vector-type).

#### Fixed

* Script parameters that SQL Server infers as `json` are now sent as `json` instead of `VARCHAR`, and no longer lose
  characters that the database's `VARCHAR` code page doesn't support.
* Generated code now compiles in projects using Microsoft.Data.SqlClient 7 or later without having to reference
  Microsoft.Bcl.AsyncInterfaces.

#### Agent skill and documentation

* The bundled agent skill is now at `skills/facil/SKILL.md` in the package instead of `skills/SKILL.md`, the layout
  that the Agent Skills specification and .NET package-skill tools expect. Update anything that reads the old path.
* The bundled agent skill no longer tells agents to commit the generated file, and no longer discourages using a
  generated module that the project's own `namespaceOrModuleDeclaration` hides from the IDE.
* The README and bundled agent skill now say that Facil drops the temp tables it loads after each call (since 3.0.0),
  so later commands can't read them. The README no longer advises dropping these temp tables yourself. See
  [Can I use temp tables?](README.md#can-i-use-temp-tables).

### 3.3.0 (2026-10-23)

* Generated code now compiles when `namespaceOrModuleDeclaration` declares a namespace, such as `namespace MyApp.DbGen`.
* The package now includes an agent skill that helps coding agents configure Facil and use the generated code. See
  the [README](README.md#agent-skill) for how to install it.

### 3.2.0 (2026-09-11)

* SQL scripts can share SQL fragments using `{{include "relative/path.sql"}}` with `expandIncludes: true`.
  See the [README](README.md#can-i-share-sql-between-scripts) for details.

### 3.1.0 (2026-09-08)

* SQL scripts, stored procedures, and temp-table definitions now support SQL Server 2025 syntax, up from SQL Server 2019,
  including `IS [NOT] DISTINCT FROM`, named `WINDOW` clauses, and `REGEXP_LIKE` predicates.

### 3.0.0 (2026-06-25)

#### Breaking

* Facil now requires .NET SDK 10.0 or later at build time for code generation. Generated runtime assets remain .NET
  Standard 2.0.
* SQL `date` now generates `DateOnly` by default. To keep the previous `DateTime` behavior, set
  `dateType: dateTime` on the top level of the ruleset. See the README for details.
* Generated temp-table row `create` overloads now use camelCase parameter names for individual row values, matching other
  generated parameter APIs.

#### Added

* `mergeBatch` table scripts now support tables where every column is part of the primary key.
* Generated code now supports SQL Server `hierarchyid` columns, parameters, table-valued parameters, and temp-table
  inputs.
* Generated code now supports SQL Server `geometry` and `geography` columns, parameters, table-valued parameters, and
  temp-table inputs through `SqlGeometry` and `SqlGeography`.
* Temp-table loading now supports name-based `SqlBulkCopy` column mappings configured through `ConfigureBulkCopy`.
* Config variables can now be interpolated inside larger values, such as appending connection-string keywords.

#### Changed

* NuGet package metadata now includes the README and links to the GitHub Release for the packaged version.
* Documentation now clarifies that lazy and reader methods do not expose stored procedure output parameters or return
  values.

#### Fixed

* Reader methods now support generated temp-table inputs, and temp tables are cleaned up after successful eager, lazy,
  async-lazy, and reader calls on caller-owned connections.
* Generated batch lookup table scripts now bracket table column names in filter predicates.
* Generated async wrappers now preserve cancellation, avoid resuming through a caller synchronization context, and lazy
  async queries now translate provider cancellation failures to `OperationCanceledException`.
* Reader APIs created from a connection string now close their internally managed connection when the returned reader is
  disposed.
* Table-valued parameters no longer double-enumerate single-use or lazy inputs while checking for emptiness.
* Unicode MAX parameters such as `NVARCHAR(MAX)` now preserve their MAX size metadata, allowing large values to
  round-trip correctly.
* Batch table scripts now match compatible table types by column schema instead of column order, ignore
  computed/generated columns and skipped table DTO columns, and allow nullable columns when a table type is named
  explicitly.
* Script analysis now accepts named `sp_executesql` parameter assignments, including fully named calls.
* Table DTO result matching can now reuse non-null DTOs across `Option` and `ValueOption` output modes when the result
  set has no nullable columns.
* Inherited parameter `buildValue` settings are now preserved when later procedure or script rules omit `buildValue`.
* Overlapping script include rules now generate each matching script only once.
* Overlapping table-script rules of the same type that resolve to the same script name now generate a single script
  instead of duplicate generated types.
* Generation now fails before writing output when multiple rulesets resolve to the same generated file, and now rejects
  temp-table definitions that would generate colliding API names.

### 2.15.2 (2026-02-02)

* Facil now writes a manifest header instead of just a single hash to the generated files. This manifest header is the
  source of truth for detecting changes that will trigger regeneration. This change also seems to have made the
  detection more resilient against insignificant environmental differences. To aid CI debugging (which was the initial
  motivation behind this change), the expected and actual manifest headers are output when the build fails due to
  `FACIL_FAIL_ON_REGENERATE` being set.
* Generation no longer warns when `except` glob patterns do not match any files.

### 2.15.1 (2026-01-31)

* The reason for regeneration is now written to the console.
* Added the environment variable `FACIL_FAIL_ON_REGENERATE` to fail builds when regeneration is triggered. This is
  likely more useful than `FACIL_FAIL_ON_CHANGED_OUTPUT` on CI, since it fails _before_ regeneration and therefore does
  not require connection strings to be present.

### 2.15.0 (2025-02-12)

* Added `GeneratedCodeAttribute` to generated code
* Fixed a warning message typo where variable names would have double `@@`

### 2.14.1 (2024-11-17)

* Reverted generator dependency Glob from 1.2.0-alpha0037 to 1.2.0-alpha0032 due to issues

### 2.14.0 (2024-11-17)

* Disabled F# 9 nullability warning (FS3261) in generated code
* Updated generator dependency FSharp.Core from 8.0.401 to 9.0.100
* Updated generator dependency Glob from 1.2.0-alpha0032 to 1.2.0-alpha0037

### 2.13.0 (2024-11-05)

* Added table script `deleteBatch`

### 2.12.0 (2024-10-16)

* Can now generate `merge` table scripts for tables with only primary key columns (will then simply insert if the row
  does not exist)
* Updated Microsoft.Data.SqlClient from 5.2.1 to 5.2.2
* Updated generator dependency Microsoft.SqlServer.TransactSql.ScriptDom from 161.9123.0 to 161.9142.1
* Updated generator dependency FSharp.Core from 8.0.301 to 8.0.401

### 2.11.0 (2024-08-18)

* Now supports overriding column nullability for table DTOs, scripts, and procedures. This can be useful to circumvent
  certain limitations of SQL Server's type inference for scripts and procedures. For example, if a computed column is
  defined as `COALESCE(NullCol, NonNullCol)`, then the column in the table DTO may be correctly inferred to be non-null,
  while in scripts and procedures it may be nullable. To use this feature, use the new YAML `nullable` key in the
  `columns` object of scripts, procedures, or table DTOs.

### 2.10.0 (2024-07-29)

* Now targets .NET Standard 2.0 (generator still requires .NET 6+ installed at build-time)
* Updated Microsoft.Data.SqlClient from 5.1.4 to 5.2.1
* Updated FSharp.SystemTextJson from 1.2.42 to 1.3.13
* Updated generator dependency Microsoft.Extensions.Configuration.Binder from 8.0.1 to 8.0.2
* Updated generator dependency Microsoft.SqlServer.TransactSql.ScriptDom from 161.9109.0 to 161.9123.0
* Updated generator dependency FSharp.Core from 8.0.200 to 8.0.301

### 2.9.1 (2024-06-24)

* Temp tables in Facil-generated `tableScripts` are now dropped if they exist before they are created. This allows using
  the same temp table name in multiple commands in the same connection.
* Updated the readme with a note about having to do temp table dropping manually for your own scripts.

### 2.9.0 (2024-04-12)

* Cancellations now throw `OperationCanceledException` instead of `SqlException`. This is a workaround
  for [dotnet/SqlClient#26](https://github.com/dotnet/SqlClient/issues/26). Strictly speaking it is a breaking change,
  but only if you rely on cancellations specifically throwing `SqlException` and not `OperationCanceledException`. This
  seems far-fetched enough that I am bumping only the minor version for this change. The above does not apply to the
  `LazyExecute*` methods returning `IAsyncEnumerable<_>`.

### 2.8.0 (2024-03-21)

* Added `Execute` methods for getting a `SqlDataReader`. While less type safe, this makes it possible to use Facil
  scripts to fetch data for legacy code that loads domain objects using `SqlDataReader` (or from related types, such as
  `DataTable`).

### 2.7.4 (2024-01-19)

* Updated Microsoft.Data.SqlClient from 5.1.2 to 5.1.4
* Updated generator dependency Microsoft.Extensions.Configuration.Binder from 8.0.0 to 8.0.1

### 2.7.3 (2023-12-13)

* Fixed source table column casing in `insertBatch` scripts

### 2.7.2 (2023-11-20)

* Now automatically ignores `GENERATE ALWAYS` columns in insert/update/merge table scripts (e.g. in temporal tables)
* Updated Microsoft.Data.SqlClient from 5.1.1 to 5.1.2
* Updated generator dependencies

### 2.7.1 (2023-08-08)

* Updated Microsoft.Data.SqlClient from 5.1.0 to 5.1.1
* Updated generator dependencies

### 2.7.0 (2023-04-18)

* Added table DTO option `mappingCtor`, which adds a constructor that accepts an object whose properties are a superset
  of the properties of the table DTO. This can be useful if you want to use the table DTO with a script that returns
  additional columns (for example representing the total number of rows, or an additional value to group by).

### 2.6.4 (2023-02-09)

* Improve some error messages when generation fails due to invalid SQL

### 2.6.3 (2023-01-24)

* Generator: Reverted Glob to 1.2.0-alpha0032 to avoid [upstream bug](https://github.com/kthompson/glob/issues/69)

### 2.6.2 (2023-01-24)

* Updated Microsoft.Data.SqlClient from 5.0.1 to 5.1.0
* Generator: Updated FSharp.SystemTextJson from 1.0.7 to 1.1.23
* Generator: Updated Microsoft.Extensions.Configuration.Binder from 7.0.1 to 7.0.2
* Generator: Updated Glob from 1.2.0-alpha0032 to 1.2.0-alpha0037

### 2.6.1 (2022-12-12)

* Fixed missing primary key in temp table for `mergeBatch` table scripts

### 2.6.0 (2022-12-10)

* Added batch insert/update/merge table scripts (`insertBatch`, `updateBatch`, and `mergeBatch`)

### 2.5.8 (2022-11-02)

* Fixed a build-time error for certain queries when using connection strings with credentials but without
  `Persist Security Info=true`
* Updated Microsoft.Data.SqlClient from 5.0.0 to 5.0.1

### 2.5.7 (2022-08-08)

* Reverted some package changes in the generator to avoid
  an [upstream bug](https://github.com/dotnet/runtime/issues/65756)

### 2.5.6 (2022-08-08)

* Updated Microsoft.Data.SqlClient from 4.1.0 to 5.0.0

### 2.5.5 (2022-07-12)

* Fixed rare bug where generation failed for stored procedures that used temp tables and required execution to infer the
  result set (i.e., where neither `sp_describe_first_result_set` nor `SET FMTONLY ON` could be used)
  ([#39](https://github.com/cmeeren/Facil/issues/39))

### 2.5.4 (2022-07-01)

* Now warns and ignores scripts with multiple columns where at least one is unnamed, instead of throwing
  NullReferenceException

### 2.5.3 (2022-06-21)

* Fixed false negative config change detections (where regeneration was skipped even if the config was changed)
* Now warns when encountering non-existent columns in table scripts

### 2.5.2 (2022-05-24)

* Fixed false negative table type compatibility result

### 2.5.1 (2022-05-24)

* Fixed regression introduced in 2.4.0 where Facil would trigger regeneration in different environments even if there
  were no changes in the config

### 2.5.0 (2022-05-24)

* Column order is now ignored when finding matching table types for table scripts
* Column order is now ignored when finding matching table DTOs for script output
* Fix compilation error when a script or procedure returns a table DTO whose name or schema is not a valid F# identifier

### 2.4.0 (2022-05-24)

* If you generate multiple files (i.e., have multiple rulesets), when you modify the YAML file, Facil will now only
  regenerate the files corresponding to the changed rulesets
* You can now use `includeColumns` as syntactic sugar in `tableDto` configurations

### 2.3.2 (2022-03-03)

* Reverted some package changes in the generator to avoid
  an [upstream bug](https://github.com/dotnet/runtime/issues/65756)

### 2.3.1 (2022-03-01)

* Fixed erroneous build-time warning
* Updated Microsoft.Data.SqlClient from 4.0.0 to 4.1.0

### 2.3.0 (2022-01-12)

* Now supports temp tables for procedures (in addition to scripts)

### 2.2.1 (2022-01-12)

* Table scripts may now use columns that are explicitly skipped in a table DTO for the same table

### 2.2.0 (2022-01-05)

* Added an optional `SqlTransaction` parameter to the `WithConnection` overload accepting a `SqlConnection`. This is now
  the preferred method of setting a transaction, and may be required for future functionality (see e.g. below). The old
  one (using `ConfigureCommand`) will continue to work, but an exception will be thrown if both methods are used.
* Scripts using temp tables now work with transactions (requires using the new `WithConnection` overload to set the
  transaction)

### 2.1.2 (2021-12-16)

* Fixed a regression in 2.1.1 where table scripts were missing if the table was not included in a table DTO rule

### 2.1.1 (2021-12-15)

* Fixed a bug where generation would fail if the database contains a table that is not actually included, and the table
  has unsupported columns
* Generation now uses a rolled-back transaction when it needs to execute procedures and scripts, so that the database is
  not changed during build-time even if the script makes changes

### 2.1.0 (2021-12-14)

* Added a `getAll` table script type that simply selects all rows from a table (`SELECT Col1, Col2 FROM TableName`)

### 2.0.0 (2021-11-29)

* Now targets only .NET 6 (both for build-time and run-time)
* Updated Microsoft.Data.SqlClient from 2.1.0 to 4.0.0. For details on which breaking changes this entails, see the
  package's [3.0.0 release notes](https://github.com/dotnet/SqlClient/blob/main/release-notes/3.0/3.0.0.md)
  and [4.0.0 release notes](https://github.com/dotnet/SqlClient/blob/main/release-notes/4.0/4.0.0.md). Notably,
  connections are now encrypted by default.

### 1.4.3 (2021-09-02)

* Fix build-time bug where scripts starting with a CTE (`WITH`) and having parameter types configured in `facil.yaml`
  required a semicolon before `WITH` to build properly. (The semicolon was required because configured parameter types
  causes Facil to insert parameter definitions at the start of the script during build. Facil now inserts the required
  semicolon automatically during this process.)

### 1.4.2 (2021-06-18)

* Added `paramDto` config key to procedures and scripts, with values `inline` (default), `nominal` (generate a nominal
  input DTO type, similar to what `result: nominal` does for output), and `skip` (replacing the old `skipParamDto`).
* Deprecated `skipParamDto`; use `paramDto: skip` instead.

### 1.4.1 (2021-04-30)

* Will now always skip computed columns in insert/update/merge table scripts

### 1.4.0 (2021-04-16)

* Will now silently ignore insert/update/merge/delete table scripts for matched views
* Procedure parameters now support `nullable` overrides, just like script parameters

### 1.3.3 (2021-04-07)

* Changed the output format of script source code to clean up and improve telemetry that picks up the script source (
  specifically, modified the script source indentation and inserted the script name in a comment at the top of the
  script)

### 1.3.2 (2021-03-19)

* Fixed table script merge (now merges based on the final name, not the template name with `{TableName}` and other
  tokens)

### 1.3.1 (2021-03-19)

* Fixed build targets on Linux

### 1.3.0 (2021-03-19)

* Added ability to generate `MERGE` table script (“upsert”)
* Added `selectColumns` as syntactic sugar for output columns in `Get*` table scripts

### 1.2.2 (2021-03-18)

* `getByColumns` and `getByColumnsBatch` table scripts now require non-null parameters even if filtering on nullable
  columns

### 1.2.1 (2021-03-18)

* Changed the new `getPrimaryKey` function from a module function to a static member on the table DTO type to avoid
  conflicts when there are table DTOs that only differ by one of them ending with `Module`

### 1.2.0 (2021-03-18)

* Add a table DTO module alongside each table DTO containing a function to get the DTO’s primary key (if none of the PK
  columns are skipped)

### 1.1.0 (2021-03-17)

* Added a public constructor to all script/procedure entry types to help reflection/SRTP (the constructor throws if
  called)

### 1.0.1 (2021-03-16)

* Fix regression causing false negatives in check for whether a table DTO can be returned by a script/procedure
* Fix bug where table DTO could not be used as a result set if it was explicitly specified using  `result`

### 1.0.0 (2021-03-16)

* Facil can now automatically generate the following simple per-table CRUD scripts, saving you from both writing and
  configuring them:
  * insert
  * update
  * delete
  * get by primary key
  * get batch by primary key
  * get by a set of arbitrary columns
  * get batch by a set of arbitrary columns

### 0.2.9 (2021-03-02)

* `tableDtos` now includes views in addition to tables

### 0.2.8 (2021-02-23)

* Improved error message when lacking permission to view the definition of a stored procedure.

### 0.2.7 (2021-02-15)

* Adjust generated code to avoid stack overflow when there are very many (several hundreds) nullable output columns, due
  to particularities of the F#
  compiler ([#9](https://github.com/cmeeren/Facil/issues/9)/[#10](https://github.com/cmeeren/Facil/issues/10),
  thanks [@davidtme](https://github.com/davidtme))

### 0.2.6 (2021-02-11)

* Make the generated code more compatible with older F# versions

### 0.2.5 (2021-02-10)

* Allow setting `result` to `nominal` for procedures and scripts, which will generate and use a normal F# record for the
  result set.

### 0.2.4 (2021-02-04)

* Made async computations for parametrized operations directly retryable (
  see [#6](https://github.com/cmeeren/Facil/issues/6) for details)

### 0.2.3 (2021-01-15)

* Fixed parameter and column inheritance

### 0.2.1 (2021-01-15)

* Fixed bug where case-transformed table DTOs used as outputs used incorrect casing

### 0.2.0 (2021-01-15)

* **Breaking:** Table DTO fields are now PascalCase so they can be easily used in DTO `WithParameter` overloads even
  when table columns are camelCase.

### 0.1.16 (2021-01-13)

* Fixed exception when passing empty TVPs

### 0.1.15 (2021-01-12)

* Automatically support dynamic SQL queries with full-text predicates (previously required `buildValue`)
* Generally check more dynamic SQL by executing script with non-zero/non-empty parameter values

### 0.1.14 (2021-01-12)

* Fixed bug where MAX length parameters in TVP would throw exception

### 0.1.13 (2021-01-08)

* The default generated file module is now public instead of internal (since internal table DTOs can’t be used in the
  DTO `WithParameter` overloads).
* Fixed bug where table DTOs with non-F#-friendly column names would fail

### 0.1.12 (2021-01-06)

* Make change detection more resilient against environment differences

### 0.1.11 (2021-01-06)

* Fix false positive change detection from v0.1.9

### 0.1.10 (2021-01-06)

* Ignore line endings when comparing script sources for determining whether to regenerate

### 0.1.9 (2021-01-06)

* Facil will no longer regenerate if connection string variable contents change. This was fundamentally flawed, since it
  meant that if you don’t want to regenerate on CI, you’d have to set up a variable with the exact same connection
  string you use locally. Now you don’t have to set up any variables on CI if you don’t intend to regenerate.

### 0.1.8 (2021-01-06)

* Fixed some edge cases with dynamic SQL

### 0.1.7 (2021-01-05)

* Add `buildValue` parameter config to work around some dynamic SQL limitations

### 0.1.6 (2021-01-04)

* Fixed parameter and column inheritance

### 0.1.5 (2021-01-04)

* Fixed ignored columns in table DTOs

### 0.1.4 (2021-01-04)

* Now parses only included stored procedures
* Fixed rare script parsing error
* Fixed script base path bug

### 0.1.3 (2021-01-04)

* Support temp tables for scripts (
  thanks [@davidtme](davidtme)!) ([#2](https://github.com/cmeeren/Facil/pull/2), [#3](https://github.com/cmeeren/Facil/issues/3))
* Added ability to configure script base path
* Added ability to ignore columns in scripts, procedures, and table DTOs [#4](https://github.com/cmeeren/Facil/issues/4)

### 0.1.2 (2020-12-17)

* Added package logo

### 0.1.1 (2020-12-17)

* Improved error message for scripts with undeclared parameters used in EXEC

### 0.1.0 (2020-12-16)

* Initial release
