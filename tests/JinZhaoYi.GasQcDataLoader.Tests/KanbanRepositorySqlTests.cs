using System.Text.RegularExpressions;
using FluentAssertions;
using JinZhaoYi.GasQcDataLoader.Configuration;
using JinZhaoYi.GasQcDataLoader.Services.Infrastructure;

namespace JinZhaoYi.GasQcDataLoader.Tests;

public sealed class KanbanRepositorySqlTests
{
    private static readonly Regex WriteKeyword = new(
        @"\b(INSERT|UPDATE|DELETE|MERGE|TRUNCATE|DROP|ALTER|CREATE|EXEC|EXECUTE|INTO)\b",
        RegexOptions.IgnoreCase);

    [Fact]
    public void Every_kanban_query_is_read_only()
    {
        var sql = KanbanSql.Build(new SchedulerTableOptions());

        foreach (var statement in sql.All)
        {
            statement.TrimStart().Should().MatchRegex(@"^(SELECT|WITH)\b");
            WriteKeyword.IsMatch(statement).Should().BeFalse(because: statement);
        }
    }

    [Fact]
    public void Queries_use_configured_table_names()
    {
        var sql = KanbanSql.Build(new SchedulerTableOptions
        {
            StdRaw = "T_STD",
            PortRaw = "T_PORT",
            ExcelPpbHistory = "T_HISTORY",
            MfgLot = "T_MFG",
            ImportErrorLog = "T_ERR"
        });

        sql.ImportCounts.Should().Contain("dbo.[T_STD]").And.Contain("dbo.[T_PORT]");
        sql.PendingLots.Should().Contain("dbo.[T_PORT]").And.Contain("dbo.[T_HISTORY]");
        sql.QcLots.Should().Contain("dbo.[T_HISTORY]").And.Contain("dbo.[T_MFG]");
        sql.ImportErrorCount.Should().Contain("dbo.[T_ERR]");
        sql.ImportErrors.Should().Contain("dbo.[T_ERR]");
        string.Concat(sql.All).Should().NotContain("ZZ_NF_GAS");
    }

    [Fact]
    public void Daily_import_counts_use_raw_create_time_for_the_board_day()
    {
        var sql = KanbanSql.Build(new SchedulerTableOptions()).ImportCounts;

        Regex.Matches(sql, @"CREATE_TIME >= @DayStart AND CREATE_TIME < @DayEnd").Count.Should().Be(4);
        sql.Should().Contain("AS StdRows").And.Contain("AS StdLots").And.Contain("AS PortRows").And.Contain("AS PortLots");
    }

    [Fact]
    public void Pending_lots_are_port_lots_missing_from_excel_ppb_history()
    {
        var sql = KanbanSql.Build(new SchedulerTableOptions()).PendingLots;

        sql.Should().Contain("FROM dbo.[ZZ_NF_GAS_QC_LOT_PORT] port");
        sql.Should().Contain("NOT EXISTS");
        sql.Should().Contain("FROM dbo.[ZZ_NF_GAS_QC_EXCEL_PPB_HISTORY] history");
        sql.Should().Contain("history.LotNo = port.LotNo");
        sql.Should().Contain("port.CREATE_TIME >= @WindowStart");
    }

    [Fact]
    public void Qc_lots_read_mfg_lot_result_for_lots_exported_in_window()
    {
        var sql = KanbanSql.Build(new SchedulerTableOptions()).QcLots;

        sql.Should().Contain("history.ExcelExportedAt >= @WindowStart");
        sql.Should().Contain("history.ExcelExportedAt < @DayEnd");
        sql.Should().Contain("FROM dbo.[ZZ_NF_GAS_MFG_LOT] lot");
        sql.Should().Contain("lot.Result");
        sql.Should().Contain("lot.FailDesc");
        sql.Should().Contain("lot.EDIT_TIME DESC");
    }

    [Fact]
    public void Import_errors_are_filtered_by_last_occurrence_and_capped()
    {
        var sql = KanbanSql.Build(new SchedulerTableOptions());

        sql.ImportErrors.Should().Contain("TOP (@ErrorLimit)");
        sql.ImportErrors.Should().Contain("ORDER BY LAST_OCCURRED_AT DESC");
        sql.ImportErrorCount.Should().Contain("LAST_OCCURRED_AT >= @WindowStart");
    }
}
