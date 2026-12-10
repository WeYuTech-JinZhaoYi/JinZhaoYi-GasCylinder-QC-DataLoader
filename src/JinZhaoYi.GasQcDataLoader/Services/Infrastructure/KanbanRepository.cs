using Dapper;
using JinZhaoYi.GasQcDataLoader.Configuration;
using JinZhaoYi.GasQcDataLoader.DataModels;
using JinZhaoYi.GasQcDataLoader.Services.Interface;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace JinZhaoYi.GasQcDataLoader.Services.Infrastructure;

// A 電子看板的唯讀查詢。只有 SELECT，不寫入任何資料表。
public sealed class KanbanRepository(
    ISqlConnectionFactory sqlConnectionFactory,
    IOptions<SchedulerOptions> options) : IKanbanRepository
{
    private const int ImportErrorListLimit = 200;

    private readonly KanbanSql _sql = KanbanSql.Build(options.Value.Tables);

    public async Task<KanbanSnapshot> GetSnapshotAsync(
        DateTime date,
        DateTime windowStart,
        CancellationToken cancellationToken)
    {
        var parameters = new
        {
            DayStart = date.Date,
            DayEnd = date.Date.AddDays(1),
            WindowStart = windowStart.Date,
            ErrorLimit = ImportErrorListLimit
        };

        await using var connection = (SqlConnection)sqlConnectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        var imports = await connection.QuerySingleAsync<KanbanImportCounts>(
            new CommandDefinition(_sql.ImportCounts, parameters, cancellationToken: cancellationToken));
        var pendingLots = await connection.QueryAsync<KanbanPendingLot>(
            new CommandDefinition(_sql.PendingLots, parameters, cancellationToken: cancellationToken));
        var qcLots = await connection.QueryAsync<KanbanQcLot>(
            new CommandDefinition(_sql.QcLots, parameters, cancellationToken: cancellationToken));
        var importErrorCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(_sql.ImportErrorCount, parameters, cancellationToken: cancellationToken));
        var importErrors = await connection.QueryAsync<KanbanImportError>(
            new CommandDefinition(_sql.ImportErrors, parameters, cancellationToken: cancellationToken));

        return new KanbanSnapshot
        {
            Imports = imports,
            PendingLots = pendingLots.ToArray(),
            QcLots = qcLots.ToArray(),
            ImportErrorCount = importErrorCount,
            ImportErrors = importErrors.ToArray()
        };
    }
}

internal sealed record KanbanSql(
    string ImportCounts,
    string PendingLots,
    string QcLots,
    string ImportErrorCount,
    string ImportErrors)
{
    public IEnumerable<string> All => [ImportCounts, PendingLots, QcLots, ImportErrorCount, ImportErrors];

    public static KanbanSql Build(SchedulerTableOptions tables)
    {
        var stdRaw = Quote(tables.StdRaw);
        var portRaw = Quote(tables.PortRaw);
        var history = Quote(tables.ExcelPpbHistory);
        var mfgLot = Quote(tables.MfgLot);
        var errorLog = Quote(tables.ImportErrorLog);

        // raw 的 CREATE_TIME 是 RawRowFactory 建立 row 時的 DateTime.Now，也就是匯入時間。
        var importCounts = $"""
            SELECT
                (SELECT COUNT(1) FROM dbo.{stdRaw} WHERE CREATE_TIME >= @DayStart AND CREATE_TIME < @DayEnd) AS StdRows,
                (SELECT COUNT(DISTINCT LotNo) FROM dbo.{stdRaw} WHERE CREATE_TIME >= @DayStart AND CREATE_TIME < @DayEnd) AS StdLots,
                (SELECT COUNT(1) FROM dbo.{portRaw} WHERE CREATE_TIME >= @DayStart AND CREATE_TIME < @DayEnd) AS PortRows,
                (SELECT COUNT(DISTINCT LotNo) FROM dbo.{portRaw} WHERE CREATE_TIME >= @DayStart AND CREATE_TIME < @DayEnd) AS PortLots
            """;

        // 待計算：區間內有 PORT raw，但 LotNo 從未出現在 Excel PPB history（尚未正式產出 Query2）。
        var pendingLots = $"""
            SELECT
                port.LotNo,
                MAX(port.SampleName) AS SampleName,
                COUNT(1) AS PortRowCount,
                MIN(port.CREATE_TIME) AS FirstImportedAt,
                MAX(port.CREATE_TIME) AS LastImportedAt
            FROM dbo.{portRaw} port
            WHERE port.CREATE_TIME >= @WindowStart
              AND port.CREATE_TIME < @DayEnd
              AND NULLIF(LTRIM(RTRIM(port.LotNo)), N'') IS NOT NULL
              AND NOT EXISTS (
                    SELECT 1
                    FROM dbo.{history} history
                    WHERE history.LotNo = port.LotNo
              )
            GROUP BY port.LotNo
            ORDER BY MAX(port.CREATE_TIME) DESC, port.LotNo
            """;

        // QC 判定：區間內正式匯出 Query2 的 LOT，讀 MFG LOT 寫回的 Result。
        // 同一 LotNo 有多筆 MFG LOT 時，沿用 repository 既有的 EDIT_TIME／CREATE_TIME／ID 排序取一筆。
        var qcLots = $"""
            WITH exported AS (
                SELECT
                    history.LotNo,
                    MAX(history.ExcelExportedAt) AS LastExportedAt
                FROM dbo.{history} history
                WHERE history.ExcelExportedAt >= @WindowStart
                  AND history.ExcelExportedAt < @DayEnd
                  AND NULLIF(LTRIM(RTRIM(history.LotNo)), N'') IS NOT NULL
                GROUP BY history.LotNo
            )
            SELECT
                exported.LotNo,
                exported.LastExportedAt,
                mfg.SampleName,
                mfg.Result,
                mfg.FailDesc,
                mfg.QcTime
            FROM exported
            OUTER APPLY (
                SELECT TOP (1)
                    lot.SamplName AS SampleName,
                    lot.Result,
                    lot.FailDesc,
                    lot.QCTime AS QcTime
                FROM dbo.{mfgLot} lot
                WHERE lot.LotNo = exported.LotNo
                ORDER BY
                    lot.EDIT_TIME DESC,
                    lot.CREATE_TIME DESC,
                    lot.ID DESC
            ) mfg
            ORDER BY exported.LastExportedAt DESC, exported.LotNo
            """;

        // 匯入錯誤表沒有「已處理」欄位，只能以最後發生時間落在區間內來列出。
        var importErrorCount = $"""
            SELECT COUNT(1)
            FROM dbo.{errorLog}
            WHERE LAST_OCCURRED_AT >= @WindowStart
              AND LAST_OCCURRED_AT < @DayEnd
            """;

        var importErrors = $"""
            SELECT TOP (@ErrorLimit)
                OCCURRED_AT AS FirstOccurredAt,
                LAST_OCCURRED_AT AS LastOccurredAt,
                CAST(OCCURRENCE_COUNT AS int) AS OccurrenceCount,
                CONVERT(nvarchar(30), LOGICAL_BATCH_DATE) AS LogicalBatchDate,
                CONVERT(nvarchar(50), PORT) AS Port,
                LOT_NO AS LotNo,
                ERROR_TYPE AS ErrorType,
                MESSAGE AS Message,
                SUGGESTED_ACTION AS SuggestedAction,
                QUANT_PATH AS QuantPath
            FROM dbo.{errorLog}
            WHERE LAST_OCCURRED_AT >= @WindowStart
              AND LAST_OCCURRED_AT < @DayEnd
            ORDER BY LAST_OCCURRED_AT DESC
            """;

        return new KanbanSql(importCounts, pendingLots, qcLots, importErrorCount, importErrors);
    }

    private static string Quote(string identifier) => $"[{identifier.Replace("]", "]]")}]";
}
