using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.FSharp.Core;

#pragma warning disable CS1591 // Missing XML comment for publicly visible type or member


namespace Facil.Runtime.CSharp
{
  [EditorBrowsable(EditorBrowsableState.Never)]
  [SuppressMessage("ReSharper", "UnusedType.Global")]
  [SuppressMessage("ReSharper", "UnusedMember.Global")]
  public static class GeneratedCodeUtils
  {
    private sealed class TempTableCleanupScope : IDisposable, IAsyncDisposable
    {
      private readonly SqlConnection _conn;
      private readonly SqlTransaction? _tran;
      private List<string>? _tempTableNames;

      public TempTableCleanupScope(SqlConnection conn, SqlTransaction? tran, List<string> tempTableNames)
      {
        _conn = conn;
        _tran = tran;
        _tempTableNames = tempTableNames;
      }

      public void Dispose()
      {
        var tempTableNames = Interlocked.Exchange(ref _tempTableNames, null);

        if (tempTableNames is not null)
          DropTempTables(_conn, tempTableNames, _tran);
      }

      public ValueTask DisposeAsync()
      {
        var tempTableNames = Interlocked.Exchange(ref _tempTableNames, null);

        return tempTableNames is null
          ? default
          : new ValueTask(DropTempTablesAsync(_conn, tempTableNames, _tran));
      }
    }

    private static async Task DropTempTablesAsync(SqlConnection conn, IReadOnlyList<string> tempTableNames,
      SqlTransaction? tran)
    {
      for (var i = tempTableNames.Count - 1; i >= 0; i--)
      {
        try
        {
          using var cmd = conn.CreateCommand();
          if (tran != null) cmd.Transaction = tran;
          cmd.CommandText = $"DROP TABLE {tempTableNames[i]}";
          await cmd.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
        }
      }
    }

    private static void DropTempTables(SqlConnection conn, IReadOnlyList<string> tempTableNames, SqlTransaction? tran)
    {
      for (var i = tempTableNames.Count - 1; i >= 0; i--)
      {
        try
        {
          using var cmd = conn.CreateCommand();
          if (tran != null) cmd.Transaction = tran;
          cmd.CommandText = $"DROP TABLE {tempTableNames[i]}";
          cmd.ExecuteNonQuery();
        }
        catch
        {
        }
      }
    }

    // SqlBulkCopy can't reliably write to JSON columns: SqlClient 5 garbles non-ASCII text, and with SqlClient 6 and
    // later, SQL Server 2025 before CU5 silently drops all rows after a NULL
    // (https://github.com/dotnet/SqlClient/issues/3737). Temp tables with JSON columns are therefore loaded through a
    // staging table with NVARCHAR(MAX) columns instead.
    private const string StagingTableName = "#FacilStaging";

    private static string QuoteName(string name) => $"[{name.Replace("]", "]]")}]";

    private static string QuoteString(string value) => $"N'{value.Replace("'", "''")}'";

    private static string GetCreateStagingTableSql(TempTableData data)
    {
      var columns = data.ColumnNames.Select(name =>
        data.JsonColumnNames.Contains(name)
          ? $"CONVERT(NVARCHAR(MAX), t.{QuoteName(name)}) AS {QuoteName(name)}"
          : $"t.{QuoteName(name)}");

      // The outer join makes the staging columns nullable, so that NOT NULL is only enforced by the actual temp table
      return
        $"SELECT TOP (0) {string.Join(", ", columns)} INTO {StagingTableName} FROM (SELECT 1 AS x) d LEFT JOIN {data.DestinationTableName} t ON 1 = 0";
    }

    // Matches how SqlBulkCopy loads a table by default: Values for identity and rowversion columns are ignored, identity
    // values follow the order of the rows, NULL is replaced by the default value (if any) of nullable columns, and
    // columns not mapped by the user (if any are mapped) are left out.
    private static string GetCopyFromStagingTableSql(TempTableData data, SqlBulkCopy bulkCopy)
    {
      var mappedColumns = bulkCopy.ColumnMappings.Cast<SqlBulkCopyColumnMapping>().Select(m =>
        string.IsNullOrEmpty(m.DestinationColumn) ? QuoteName(data.ColumnNames[m.DestinationOrdinal])
        : m.DestinationColumn.StartsWith("[", StringComparison.Ordinal) ? m.DestinationColumn
        : QuoteName(m.DestinationColumn)).ToList();

      var mappedColumnsFilter = mappedColumns.Count == 0
        ? ""
        : $"AND QUOTENAME(c.name) COLLATE Latin1_General_100_CI_AS IN ({string.Join(", ", mappedColumns.Select(QuoteString))})";

      return $@"
DECLARE @columns NVARCHAR(MAX), @values NVARCHAR(MAX), @orderBy NVARCHAR(MAX) = N''

SELECT
  @columns = STRING_AGG(CONVERT(NVARCHAR(MAX), QUOTENAME(c.name)), N', ') WITHIN GROUP (ORDER BY c.column_id),
  @values = STRING_AGG(
    CASE
      WHEN d.definition IS NULL OR c.is_nullable = 0 THEN CONVERT(NVARCHAR(MAX), QUOTENAME(c.name))
      WHEN c.system_type_id = 244 /* json */ THEN N'ISNULL(' + QUOTENAME(c.name) + N', CONVERT(NVARCHAR(MAX), ' + d.definition + N'))'
      ELSE N'ISNULL(' + QUOTENAME(c.name) + N', ' + d.definition + N')'
    END,
    N', '
  ) WITHIN GROUP (ORDER BY c.column_id)
FROM tempdb.sys.columns c
LEFT JOIN tempdb.sys.default_constraints d ON d.object_id = c.default_object_id
WHERE c.object_id = OBJECT_ID({QuoteString("tempdb.." + data.DestinationTableName)})
  AND c.is_identity = 0
  AND c.system_type_id <> 189 -- rowversion
  {mappedColumnsFilter}

-- The staging table inherits the identity property, so its identity values reflect the order of the rows
SELECT @orderBy = N' ORDER BY ' + QUOTENAME(name) + IIF(CONVERT(DECIMAL(38, 0), increment_value) < 0, N' DESC', N'')
FROM tempdb.sys.identity_columns
WHERE object_id = OBJECT_ID(N'tempdb..{StagingTableName}')

DECLARE @sql NVARCHAR(MAX) =
  {QuoteString($"INSERT INTO {data.DestinationTableName} (")} + @columns + N') SELECT ' + @values + N' FROM {StagingTableName}' + @orderBy

EXEC sys.sp_executesql @sql";
    }

    private static SqlCommand CreateLoadCommand(SqlConnection conn, SqlTransaction? tran, string sql, int timeout)
    {
      var cmd = conn.CreateCommand();
      if (tran != null) cmd.Transaction = tran;
      cmd.CommandText = sql;
      cmd.CommandTimeout = timeout;
      return cmd;
    }

    private static async Task<TempTableCleanupScope> LoadTempTablesAsync(SqlConnection conn,
      IEnumerable<TempTableData> tempTableData,
      SqlTransaction? tran, CancellationToken ct)
    {
      var createdTempTableNames = new List<string>();

      try
      {
        foreach (var data in tempTableData)
        {
          using var cmd = conn.CreateCommand();
          if (tran != null) cmd.Transaction = tran;
          // Note: If there is ever a need for letting users configure the command,
          // do not use the configureCmd parameter passed to methods on this class,
          // which also sets any parameters.
          cmd.CommandText = data.Definition;
          await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
          createdTempTableNames.Add(data.DestinationTableName);

          using var bulkCopy = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, tran)
            { DestinationTableName = data.DestinationTableName };
          data.ConfigureBulkCopy(bulkCopy);
          using var reader = new TempTableLoader(data.ColumnNames, data.NumFields, data.Data);

          if (data.JsonColumnNames.Length == 0)
          {
            await bulkCopy.WriteToServerAsync(reader, ct).ConfigureAwait(false);
            continue;
          }

          using var createStagingCmd =
            CreateLoadCommand(conn, tran, GetCreateStagingTableSql(data), bulkCopy.BulkCopyTimeout);
          await createStagingCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
          createdTempTableNames.Add(StagingTableName);

          bulkCopy.DestinationTableName = StagingTableName;
          await bulkCopy.WriteToServerAsync(reader, ct).ConfigureAwait(false);

          using var copyCmd =
            CreateLoadCommand(conn, tran, GetCopyFromStagingTableSql(data, bulkCopy), bulkCopy.BulkCopyTimeout);
          await copyCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

          using var dropStagingCmd =
            CreateLoadCommand(conn, tran, $"DROP TABLE {StagingTableName}", bulkCopy.BulkCopyTimeout);
          await dropStagingCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
          createdTempTableNames.Remove(StagingTableName);
        }
      }
      catch
      {
        await DropTempTablesAsync(conn, createdTempTableNames, tran).ConfigureAwait(false);
        throw;
      }

      return new TempTableCleanupScope(conn, tran, createdTempTableNames);
    }

    private static TempTableCleanupScope LoadTempTables(SqlConnection conn, IEnumerable<TempTableData> tempTableData,
      SqlTransaction? tran)
    {
      var createdTempTableNames = new List<string>();

      try
      {
        foreach (var data in tempTableData)
        {
          using var cmd = conn.CreateCommand();
          if (tran != null) cmd.Transaction = tran;
          // Note: If there is ever a need for letting users configure the command,
          // do not use the configureCmd parameter passed to methods on this class,
          // which also sets any parameters.
          cmd.CommandText = data.Definition;
          cmd.ExecuteNonQuery();
          createdTempTableNames.Add(data.DestinationTableName);

          using var bulkCopy = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, tran)
            { DestinationTableName = data.DestinationTableName };
          data.ConfigureBulkCopy(bulkCopy);
          using var reader = new TempTableLoader(data.ColumnNames, data.NumFields, data.Data);

          if (data.JsonColumnNames.Length == 0)
          {
            bulkCopy.WriteToServer(reader);
            continue;
          }

          using var createStagingCmd =
            CreateLoadCommand(conn, tran, GetCreateStagingTableSql(data), bulkCopy.BulkCopyTimeout);
          createStagingCmd.ExecuteNonQuery();
          createdTempTableNames.Add(StagingTableName);

          bulkCopy.DestinationTableName = StagingTableName;
          bulkCopy.WriteToServer(reader);

          using var copyCmd =
            CreateLoadCommand(conn, tran, GetCopyFromStagingTableSql(data, bulkCopy), bulkCopy.BulkCopyTimeout);
          copyCmd.ExecuteNonQuery();

          using var dropStagingCmd =
            CreateLoadCommand(conn, tran, $"DROP TABLE {StagingTableName}", bulkCopy.BulkCopyTimeout);
          dropStagingCmd.ExecuteNonQuery();
          createdTempTableNames.Remove(StagingTableName);
        }
      }
      catch
      {
        DropTempTables(conn, createdTempTableNames, tran);
        throw;
      }

      return new TempTableCleanupScope(conn, tran, createdTempTableNames);
    }

    private static void ConfigureCommand(SqlCommand cmd, SqlTransaction? tran, Action<SqlCommand> configureCmd)
    {
      configureCmd(cmd);
      if (tran == null) return;
      if (cmd.Transaction != null)
        throw new Exception(
          "Transaction must not be set both WithConnection and ConfigureCommand; prefer WithConnection");

      cmd.Transaction = tran;
    }

    public static async IAsyncEnumerable<T> HandleSqlExceptionCancellation<T>(IAsyncEnumerable<T> items,
      [EnumeratorCancellation] CancellationToken ct)
    {
      await using var e = items.GetAsyncEnumerator(ct);

      while (true)
      {
        bool hasItem;

        try
        {
          hasItem = await e.MoveNextAsync().ConfigureAwait(false);
        }
        catch (SqlException ex) when (ct.IsCancellationRequested && ex.Number == 0 && ex.State == 0 && ex.Class == 11)
        {
          throw new OperationCanceledException(null, ex, ct);
        }

        if (!hasItem)
          yield break;

        yield return e.Current;
      }
    }

    public static async Task<List<T>> ExecuteQueryEagerAsync<T>(SqlConnection? existingConn, SqlTransaction? tran,
      string? connStr, Action<SqlConnection> configureNewConn, Action<SqlCommand> configureCmd,
      Action<SqlDataReader> initOrdinals, Func<SqlDataReader, T> getItem, IEnumerable<TempTableData> tempTableData,
      CancellationToken ct)
    {
      if (existingConn is not null)
      {
        await using var tempTables = await LoadTempTablesAsync(existingConn, tempTableData, tran, ct);
        using var cmd = existingConn.CreateCommand();
        ConfigureCommand(cmd, tran, configureCmd);
        using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleResult, ct).ConfigureAwait(false);
        var list = new List<T>();
        if (!reader.HasRows) return list;
        initOrdinals(reader);
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) list.Add(getItem(reader));
        return list;
      }

      // ReSharper disable once InvertIf
      if (connStr is not null)
      {
        using var conn = new SqlConnection(connStr);
        configureNewConn(conn);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var tempTables = await LoadTempTablesAsync(conn, tempTableData, tran, ct);
        using var cmd = conn.CreateCommand();
        configureCmd(cmd);
        using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleResult, ct).ConfigureAwait(false);
        var list = new List<T>();
        if (!reader.HasRows) return list;
        initOrdinals(reader);
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) list.Add(getItem(reader));
        return list;
      }

      throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
    }

    public static async Task<List<T>> ExecuteQueryEagerAsyncWithSyncRead<T>(SqlConnection? existingConn,
      SqlTransaction? tran, string? connStr, Action<SqlConnection> configureNewConn, Action<SqlCommand> configureCmd,
      Action<SqlDataReader> initOrdinals, Func<SqlDataReader, T> getItem, IEnumerable<TempTableData> tempTableData,
      CancellationToken ct)
    {
      if (existingConn is not null)
      {
        await using var tempTables = await LoadTempTablesAsync(existingConn, tempTableData, tran, ct);
        using var cmd = existingConn.CreateCommand();
        ConfigureCommand(cmd, tran, configureCmd);
        using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleResult, ct).ConfigureAwait(false);
        var list = new List<T>();
        if (!reader.HasRows) return list;
        initOrdinals(reader);
        // ReSharper disable once MethodHasAsyncOverloadWithCancellation
        while (reader.Read()) list.Add(getItem(reader));
        return list;
      }

      // ReSharper disable once InvertIf
      if (connStr is not null)
      {
        using var conn = new SqlConnection(connStr);
        configureNewConn(conn);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var tempTables = await LoadTempTablesAsync(conn, tempTableData, tran, ct);
        using var cmd = conn.CreateCommand();
        configureCmd(cmd);
        using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleResult, ct).ConfigureAwait(false);
        var list = new List<T>();
        if (!reader.HasRows) return list;
        initOrdinals(reader);
        // ReSharper disable once MethodHasAsyncOverloadWithCancellation
        while (reader.Read()) list.Add(getItem(reader));
        return list;
      }

      throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
    }

    public static List<T> ExecuteQueryEager<T>(SqlConnection? existingConn, SqlTransaction? tran, string? connStr,
      Action<SqlConnection> configureNewConn, Action<SqlCommand> configureCmd, Action<SqlDataReader> initOrdinals,
      Func<SqlDataReader, T> getItem, IEnumerable<TempTableData> tempTableData)
    {
      if (existingConn is not null)
      {
        using var tempTables = LoadTempTables(existingConn, tempTableData, tran);
        using var cmd = existingConn.CreateCommand();
        ConfigureCommand(cmd, tran, configureCmd);
        using var reader = cmd.ExecuteReader(CommandBehavior.SingleResult);
        var list = new List<T>();
        if (!reader.HasRows) return list;
        initOrdinals(reader);
        while (reader.Read()) list.Add(getItem(reader));
        return list;
      }

      // ReSharper disable once InvertIf
      if (connStr is not null)
      {
        using var conn = new SqlConnection(connStr);
        configureNewConn(conn);
        conn.Open();
        using var tempTables = LoadTempTables(conn, tempTableData, tran);
        using var cmd = conn.CreateCommand();
        configureCmd(cmd);
        using var reader = cmd.ExecuteReader(CommandBehavior.SingleResult);
        var list = new List<T>();
        if (!reader.HasRows) return list;
        initOrdinals(reader);
        while (reader.Read()) list.Add(getItem(reader));
        return list;
      }

      throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
    }

    public static async IAsyncEnumerable<T> ExecuteQueryLazyAsync<T>(SqlConnection? existingConn, SqlTransaction? tran,
      string? connStr, Action<SqlConnection> configureNewConn, Action<SqlCommand> configureCmd,
      Action<SqlDataReader> initOrdinals, Func<SqlDataReader, T> getItem, IEnumerable<TempTableData> tempTableData,
      [EnumeratorCancellation] CancellationToken ct)
    {
      if (existingConn is not null)
      {
        await using var tempTables = await LoadTempTablesAsync(existingConn, tempTableData, tran, ct);
        using var cmd = existingConn.CreateCommand();
        ConfigureCommand(cmd, tran, configureCmd);
        using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleResult, ct).ConfigureAwait(false);
        if (!reader.HasRows) yield break;
        initOrdinals(reader);
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) yield return getItem(reader);
      }
      else if (connStr is not null)
      {
        using var conn = new SqlConnection(connStr);
        configureNewConn(conn);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var tempTables = await LoadTempTablesAsync(conn, tempTableData, tran, ct);
        using var cmd = conn.CreateCommand();
        configureCmd(cmd);
        using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleResult, ct).ConfigureAwait(false);
        if (!reader.HasRows) yield break;
        initOrdinals(reader);
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) yield return getItem(reader);
      }
      else
      {
        throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
      }
    }

    public static async IAsyncEnumerable<T> ExecuteQueryLazyAsyncWithSyncRead<T>(SqlConnection? existingConn,
      SqlTransaction? tran, string? connStr, Action<SqlConnection> configureNewConn, Action<SqlCommand> configureCmd,
      Action<SqlDataReader> initOrdinals, Func<SqlDataReader, T> getItem, IEnumerable<TempTableData> tempTableData,
      [EnumeratorCancellation] CancellationToken ct)
    {
      if (existingConn is not null)
      {
        await using var tempTables = await LoadTempTablesAsync(existingConn, tempTableData, tran, ct);
        using var cmd = existingConn.CreateCommand();
        ConfigureCommand(cmd, tran, configureCmd);
        using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleResult, ct).ConfigureAwait(false);
        if (!reader.HasRows) yield break;
        initOrdinals(reader);
        // ReSharper disable once MethodHasAsyncOverloadWithCancellation
        while (reader.Read()) yield return getItem(reader);
      }
      else if (connStr is not null)
      {
        using var conn = new SqlConnection(connStr);
        configureNewConn(conn);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var tempTables = await LoadTempTablesAsync(conn, tempTableData, tran, ct);
        using var cmd = conn.CreateCommand();
        configureCmd(cmd);
        using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleResult, ct).ConfigureAwait(false);
        if (!reader.HasRows) yield break;
        initOrdinals(reader);
        // ReSharper disable once MethodHasAsyncOverloadWithCancellation
        while (reader.Read()) yield return getItem(reader);
      }
      else
      {
        throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
      }
    }

    public static IEnumerable<T> ExecuteQueryLazy<T>(SqlConnection? existingConn, SqlTransaction? tran, string? connStr,
      Action<SqlConnection> configureNewConn, Action<SqlCommand> configureCmd, Action<SqlDataReader> initOrdinals,
      Func<SqlDataReader, T> getItem, IEnumerable<TempTableData> tempTableData)
    {
      if (existingConn is not null)
      {
        using var tempTables = LoadTempTables(existingConn, tempTableData, tran);
        using var cmd = existingConn.CreateCommand();
        ConfigureCommand(cmd, tran, configureCmd);
        using var reader = cmd.ExecuteReader(CommandBehavior.SingleResult);
        if (!reader.HasRows) yield break;
        initOrdinals(reader);
        while (reader.Read()) yield return getItem(reader);
      }
      else if (connStr is not null)
      {
        using var conn = new SqlConnection(connStr);
        configureNewConn(conn);
        conn.Open();
        using var tempTables = LoadTempTables(conn, tempTableData, tran);
        using var cmd = conn.CreateCommand();
        configureCmd(cmd);
        using var reader = cmd.ExecuteReader(CommandBehavior.SingleResult);
        if (!reader.HasRows) yield break;
        initOrdinals(reader);
        while (reader.Read()) yield return getItem(reader);
      }
      else
      {
        throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
      }
    }

    public static async Task<FSharpOption<T>> ExecuteQuerySingleAsync<T>(SqlConnection? existingConn,
      SqlTransaction? tran, string? connStr, Action<SqlConnection> configureNewConn, Action<SqlCommand> configureCmd,
      Action<SqlDataReader> initOrdinals, Func<SqlDataReader, T> getItem, IEnumerable<TempTableData> tempTableData,
      CancellationToken ct)
    {
      if (existingConn is not null)
      {
        await using var tempTables = await LoadTempTablesAsync(existingConn, tempTableData, tran, ct);
        using var cmd = existingConn.CreateCommand();
        ConfigureCommand(cmd, tran, configureCmd);
        using var reader = await cmd
          .ExecuteReaderAsync(CommandBehavior.SingleResult | CommandBehavior.SingleRow, ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return FSharpOption<T>.None;
        initOrdinals(reader);
        return FSharpOption<T>.Some(getItem(reader));
      }

      // ReSharper disable once InvertIf
      if (connStr is not null)
      {
        using var conn = new SqlConnection(connStr);
        configureNewConn(conn);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var tempTables = await LoadTempTablesAsync(conn, tempTableData, tran, ct);
        using var cmd = conn.CreateCommand();
        configureCmd(cmd);
        using var reader = await cmd
          .ExecuteReaderAsync(CommandBehavior.SingleResult | CommandBehavior.SingleRow, ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return FSharpOption<T>.None;
        initOrdinals(reader);
        return FSharpOption<T>.Some(getItem(reader));
      }

      throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
    }

    public static async Task<FSharpValueOption<T>> ExecuteQuerySingleAsyncVoption<T>(SqlConnection? existingConn,
      SqlTransaction? tran, string? connStr, Action<SqlConnection> configureNewConn, Action<SqlCommand> configureCmd,
      Action<SqlDataReader> initOrdinals, Func<SqlDataReader, T> getItem, IEnumerable<TempTableData> tempTableData,
      CancellationToken ct)
    {
      if (existingConn is not null)
      {
        await using var tempTables = await LoadTempTablesAsync(existingConn, tempTableData, tran, ct);
        using var cmd = existingConn.CreateCommand();
        ConfigureCommand(cmd, tran, configureCmd);
        using var reader = await cmd
          .ExecuteReaderAsync(CommandBehavior.SingleResult | CommandBehavior.SingleRow, ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return FSharpValueOption<T>.None;
        initOrdinals(reader);
        return FSharpValueOption<T>.Some(getItem(reader));
      }

      // ReSharper disable once InvertIf
      if (connStr is not null)
      {
        using var conn = new SqlConnection(connStr);
        configureNewConn(conn);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var tempTables = await LoadTempTablesAsync(conn, tempTableData, tran, ct);
        using var cmd = conn.CreateCommand();
        configureCmd(cmd);
        using var reader = await cmd
          .ExecuteReaderAsync(CommandBehavior.SingleResult | CommandBehavior.SingleRow, ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return FSharpValueOption<T>.None;
        initOrdinals(reader);
        return FSharpValueOption<T>.Some(getItem(reader));
      }

      throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
    }

    public static FSharpOption<T> ExecuteQuerySingle<T>(SqlConnection? existingConn, SqlTransaction? tran,
      string? connStr, Action<SqlConnection> configureNewConn, Action<SqlCommand> configureCmd,
      Action<SqlDataReader> initOrdinals, Func<SqlDataReader, T> getItem, IEnumerable<TempTableData> tempTableData)
    {
      if (existingConn is not null)
      {
        using var tempTables = LoadTempTables(existingConn, tempTableData, tran);
        using var cmd = existingConn.CreateCommand();
        ConfigureCommand(cmd, tran, configureCmd);
        using var reader = cmd.ExecuteReader(CommandBehavior.SingleResult | CommandBehavior.SingleRow);
        if (!reader.Read()) return FSharpOption<T>.None;
        initOrdinals(reader);
        return FSharpOption<T>.Some(getItem(reader));
      }

      // ReSharper disable once InvertIf
      if (connStr is not null)
      {
        using var conn = new SqlConnection(connStr);
        configureNewConn(conn);
        conn.Open();
        using var tempTables = LoadTempTables(conn, tempTableData, tran);
        using var cmd = conn.CreateCommand();
        configureCmd(cmd);
        using var reader = cmd.ExecuteReader(CommandBehavior.SingleResult | CommandBehavior.SingleRow);
        if (!reader.Read()) return FSharpOption<T>.None;
        initOrdinals(reader);
        return FSharpOption<T>.Some(getItem(reader));
      }

      throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
    }

    public static FSharpValueOption<T> ExecuteQuerySingleVoption<T>(SqlConnection? existingConn, SqlTransaction? tran,
      string? connStr, Action<SqlConnection> configureNewConn, Action<SqlCommand> configureCmd,
      Action<SqlDataReader> initOrdinals, Func<SqlDataReader, T> getItem, IEnumerable<TempTableData> tempTableData)
    {
      if (existingConn is not null)
      {
        using var tempTables = LoadTempTables(existingConn, tempTableData, tran);
        using var cmd = existingConn.CreateCommand();
        ConfigureCommand(cmd, tran, configureCmd);
        using var reader = cmd.ExecuteReader(CommandBehavior.SingleResult | CommandBehavior.SingleRow);
        if (!reader.Read()) return FSharpValueOption<T>.None;
        initOrdinals(reader);
        return FSharpValueOption<T>.Some(getItem(reader));
      }

      // ReSharper disable once InvertIf
      if (connStr is not null)
      {
        using var conn = new SqlConnection(connStr);
        configureNewConn(conn);
        conn.Open();
        using var tempTables = LoadTempTables(conn, tempTableData, tran);
        using var cmd = conn.CreateCommand();
        configureCmd(cmd);
        using var reader = cmd.ExecuteReader(CommandBehavior.SingleResult | CommandBehavior.SingleRow);
        if (!reader.Read()) return FSharpValueOption<T>.None;
        initOrdinals(reader);
        return FSharpValueOption<T>.Some(getItem(reader));
      }

      throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
    }

    public static async Task<(SqlConnection?, SqlCommand, SqlDataReader, IDisposable)> ExecuteReaderAsync(
      SqlConnection? existingConn, SqlTransaction? tran, string? connStr, Action<SqlConnection> configureNewConn,
      Action<SqlCommand> configureCmd, IEnumerable<TempTableData> tempTableData, bool singleRow, CancellationToken ct)
    {
      var commandBehavior =
        singleRow ? CommandBehavior.SingleResult | CommandBehavior.SingleRow : CommandBehavior.SingleResult;

      if (existingConn is not null)
      {
        var tempTables = await LoadTempTablesAsync(existingConn, tempTableData, tran, ct);
        var cmd = existingConn.CreateCommand();
        try
        {
          ConfigureCommand(cmd, tran, configureCmd);
          var reader = await cmd.ExecuteReaderAsync(commandBehavior, ct).ConfigureAwait(false);
          return (null, cmd, reader, tempTables);
        }
        catch (Exception)
        {
          cmd.Dispose();
          await tempTables.DisposeAsync().ConfigureAwait(false);
          throw;
        }
      }

      // ReSharper disable once InvertIf
      if (connStr is not null)
      {
        var conn = new SqlConnection(connStr);
        try
        {
          configureNewConn(conn);
          await conn.OpenAsync(ct).ConfigureAwait(false);
          var tempTables = await LoadTempTablesAsync(conn, tempTableData, tran, ct);
          var cmd = conn.CreateCommand();
          try
          {
            configureCmd(cmd);
            var reader = await cmd.ExecuteReaderAsync(commandBehavior, ct).ConfigureAwait(false);
            return (conn, cmd, reader, tempTables);
          }
          catch (Exception)
          {
            cmd.Dispose();
            await tempTables.DisposeAsync().ConfigureAwait(false);
            throw;
          }
        }
        catch (Exception)
        {
          conn.Dispose();
          throw;
        }
      }

      throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
    }

    public static (SqlConnection?, SqlCommand, SqlDataReader, IDisposable) ExecuteReader(
      SqlConnection? existingConn, SqlTransaction? tran, string? connStr, Action<SqlConnection> configureNewConn,
      Action<SqlCommand> configureCmd, IEnumerable<TempTableData> tempTableData, bool singleRow)
    {
      var commandBehavior =
        singleRow ? CommandBehavior.SingleResult | CommandBehavior.SingleRow : CommandBehavior.SingleResult;

      if (existingConn is not null)
      {
        var tempTables = LoadTempTables(existingConn, tempTableData, tran);
        var cmd = existingConn.CreateCommand();
        try
        {
          ConfigureCommand(cmd, tran, configureCmd);
          var reader = cmd.ExecuteReader(commandBehavior);
          return (null, cmd, reader, tempTables);
        }
        catch (Exception)
        {
          cmd.Dispose();
          tempTables.Dispose();
          throw;
        }
      }

      // ReSharper disable once InvertIf
      if (connStr is not null)
      {
        var conn = new SqlConnection(connStr);
        try
        {
          configureNewConn(conn);
          conn.Open();
          var tempTables = LoadTempTables(conn, tempTableData, tran);
          var cmd = conn.CreateCommand();
          try
          {
            configureCmd(cmd);
            var reader = cmd.ExecuteReader(commandBehavior);
            return (conn, cmd, reader, tempTables);
          }
          catch (Exception)
          {
            cmd.Dispose();
            tempTables.Dispose();
            throw;
          }
        }
        catch (Exception)
        {
          conn.Dispose();
          throw;
        }
      }

      throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
    }

    public static async Task<int> ExecuteNonQueryAsync(SqlConnection? existingConn, SqlTransaction? tran,
      string? connStr, Action<SqlConnection> configureNewConn, Action<SqlCommand> configureCmd,
      IEnumerable<TempTableData> tempTableData, CancellationToken ct)
    {
      if (existingConn is not null)
      {
        await using var tempTables = await LoadTempTablesAsync(existingConn, tempTableData, tran, ct);
        using var cmd = existingConn.CreateCommand();
        ConfigureCommand(cmd, tran, configureCmd);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
      }

      // ReSharper disable once InvertIf
      if (connStr is not null)
      {
        using var conn = new SqlConnection(connStr);
        configureNewConn(conn);
        await conn.OpenAsync(ct);
        await using var tempTables = await LoadTempTablesAsync(conn, tempTableData, tran, ct);
        using var cmd = conn.CreateCommand();
        configureCmd(cmd);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
      }

      throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
    }

    public static int ExecuteNonQuery(SqlConnection? existingConn, SqlTransaction? tran, string? connStr,
      Action<SqlConnection> configureNewConn, Action<SqlCommand> configureCmd, IEnumerable<TempTableData> tempTableData)
    {
      if (existingConn is not null)
      {
        using var tempTables = LoadTempTables(existingConn, tempTableData, tran);
        using var cmd = existingConn.CreateCommand();
        ConfigureCommand(cmd, tran, configureCmd);
        return cmd.ExecuteNonQuery();
      }

      // ReSharper disable once InvertIf
      if (connStr is not null)
      {
        using var conn = new SqlConnection(connStr);
        configureNewConn(conn);
        conn.Open();
        using var tempTables = LoadTempTables(conn, tempTableData, tran);
        using var cmd = conn.CreateCommand();
        configureCmd(cmd);
        return cmd.ExecuteNonQuery();
      }

      throw new Exception($"{nameof(existingConn)} and {nameof(connStr)} may not both be null");
    }
  }
}
