using FluentAssertions;
using JinZhaoYi.GasQcDataLoader.DataModels;
using JinZhaoYi.GasQcDataLoader.Services.Service;

namespace JinZhaoYi.GasQcDataLoader.Tests;

public sealed class KanbanBoardBuilderTests
{
    private static readonly DateTime BoardDate = new(2026, 12, 10);

    [Theory]
    [InlineData(1, "2026-12-10")]
    [InlineData(7, "2026-12-04")]
    [InlineData(30, "2026-11-11")]
    public void Window_includes_board_date_and_counts_back_lookback_days(int days, string expectedStart)
    {
        KanbanBoardBuilder.GetWindowStart(BoardDate.AddHours(15), days)
            .Should().Be(DateTime.Parse(expectedStart));
    }

    [Fact]
    public void Qc_counts_split_day_and_window_by_export_date()
    {
        var snapshot = new KanbanSnapshot
        {
            QcLots =
            [
                Lot("11111111111", "Pass", BoardDate.AddHours(9)),
                Lot("22222222222", "Fail", BoardDate.AddHours(10), "濃度超出上下限：Benzene"),
                Lot("33333333333", "pass", BoardDate.AddDays(-1).AddHours(16)),
                Lot("44444444444", "FAIL", BoardDate.AddDays(-3)),
                Lot("55555555555", null, BoardDate.AddHours(11))
            ]
        };

        var board = KanbanBoardBuilder.Build(BoardDate, 7, snapshot, BoardDate.AddHours(12));

        board.Qc.Day.Should().BeEquivalentTo(new KanbanQcCounts { Pass = 1, Fail = 1, Other = 1 });
        board.Qc.Window.Should().BeEquivalentTo(new KanbanQcCounts { Pass = 2, Fail = 2, Other = 1 });
        board.Qc.DayLots.Select(lot => lot.LotNo)
            .Should().Equal("11111111111", "22222222222", "55555555555");
    }

    [Fact]
    public void Todo_lists_every_fail_lot_in_window_and_passes_import_errors_through()
    {
        var error = new KanbanImportError { ErrorType = "MfgLotNotFound", LotNo = "99999999999", OccurrenceCount = 3 };
        var snapshot = new KanbanSnapshot
        {
            QcLots =
            [
                Lot("11111111111", "Pass", BoardDate),
                Lot("22222222222", " Fail ", BoardDate.AddDays(-5), "分析後壓力不足"),
                Lot("33333333333", "Fail", BoardDate.AddHours(8))
            ],
            ImportErrorCount = 250,
            ImportErrors = [error]
        };

        var board = KanbanBoardBuilder.Build(BoardDate, 30, snapshot, BoardDate);

        board.Todo.QcFailLots.Select(lot => lot.LotNo).Should().Equal("22222222222", "33333333333");
        board.Todo.ImportErrorCount.Should().Be(250);
        board.Todo.ImportErrors.Should().ContainSingle().Which.Should().BeSameAs(error);
    }

    [Fact]
    public void Board_carries_import_counts_pending_lots_and_window_labels()
    {
        var imports = new KanbanImportCounts { StdRows = 12, StdLots = 2, PortRows = 48, PortLots = 6 };
        var snapshot = new KanbanSnapshot
        {
            Imports = imports,
            PendingLots =
            [
                new KanbanPendingLot { LotNo = "12345678901", PortRowCount = 8 },
                new KanbanPendingLot { LotNo = "12345678902", PortRowCount = 4 }
            ]
        };
        var generatedAt = BoardDate.AddHours(13).AddMinutes(5);

        var board = KanbanBoardBuilder.Build(BoardDate.AddHours(13), 14, snapshot, generatedAt);

        board.Date.Should().Be("20261210");
        board.WindowStartDate.Should().Be("20261127");
        board.LookbackDays.Should().Be(14);
        board.GeneratedAt.Should().Be(generatedAt);
        board.Imports.Should().BeSameAs(imports);
        board.Pending.LotCount.Should().Be(2);
        board.Pending.Lots.Select(lot => lot.LotNo).Should().Equal("12345678901", "12345678902");
        board.Qc.Day.Should().BeEquivalentTo(new KanbanQcCounts());
        board.Todo.QcFailLots.Should().BeEmpty();
    }

    private static KanbanQcLot Lot(string lotNo, string? result, DateTime exportedAt, string? failDesc = null) =>
        new() { LotNo = lotNo, Result = result, LastExportedAt = exportedAt, FailDesc = failDesc };
}
