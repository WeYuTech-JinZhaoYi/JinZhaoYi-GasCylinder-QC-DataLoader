using System.Globalization;
using JinZhaoYi.GasQcDataLoader.DataModels;

namespace JinZhaoYi.GasQcDataLoader.Services.Service;

public static class KanbanBoardBuilder
{
    public const int DefaultLookbackDays = 30;

    public const int MaxLookbackDays = 365;

    // 區間含 date 當天：lookbackDays=1 只看當天。
    public static DateTime GetWindowStart(DateTime date, int lookbackDays) =>
        date.Date.AddDays(1 - lookbackDays);

    public static KanbanBoardResponse Build(
        DateTime date,
        int lookbackDays,
        KanbanSnapshot snapshot,
        DateTime generatedAt)
    {
        var day = date.Date;
        var dayLots = snapshot.QcLots
            .Where(lot => lot.LastExportedAt.Date == day)
            .ToArray();
        var failLots = snapshot.QcLots
            .Where(lot => IsResult(lot, QcResultValues.Fail))
            .ToArray();

        return new KanbanBoardResponse
        {
            Date = FormatDate(day),
            WindowStartDate = FormatDate(GetWindowStart(day, lookbackDays)),
            LookbackDays = lookbackDays,
            GeneratedAt = generatedAt,
            Imports = snapshot.Imports,
            Pending = new KanbanPendingSummary
            {
                LotCount = snapshot.PendingLots.Count,
                Lots = snapshot.PendingLots
            },
            Qc = new KanbanQcSummary
            {
                Day = Count(dayLots),
                Window = Count(snapshot.QcLots),
                DayLots = dayLots
            },
            Todo = new KanbanTodoSummary
            {
                ImportErrorCount = snapshot.ImportErrorCount,
                ImportErrors = snapshot.ImportErrors,
                QcFailLots = failLots
            }
        };
    }

    private static KanbanQcCounts Count(IReadOnlyCollection<KanbanQcLot> lots)
    {
        var pass = lots.Count(lot => IsResult(lot, QcResultValues.Pass));
        var fail = lots.Count(lot => IsResult(lot, QcResultValues.Fail));
        return new KanbanQcCounts { Pass = pass, Fail = fail, Other = lots.Count - pass - fail };
    }

    private static bool IsResult(KanbanQcLot lot, string expected) =>
        string.Equals(lot.Result?.Trim(), expected, StringComparison.OrdinalIgnoreCase);

    private static string FormatDate(DateTime value) =>
        value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
}
