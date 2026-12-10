namespace JinZhaoYi.GasQcDataLoader.DataModels;

// 看板只讀既有資料表；以下 row 型別是唯讀查詢的結果，不對應任何新表。

public sealed class KanbanImportCounts
{
    public int StdRows { get; init; }

    public int StdLots { get; init; }

    public int PortRows { get; init; }

    public int PortLots { get; init; }
}

public sealed class KanbanPendingLot
{
    public string LotNo { get; init; } = string.Empty;

    public string? SampleName { get; init; }

    public int PortRowCount { get; init; }

    public DateTime? FirstImportedAt { get; init; }

    public DateTime? LastImportedAt { get; init; }
}

public sealed class KanbanQcLot
{
    public string LotNo { get; init; } = string.Empty;

    public string? SampleName { get; init; }

    // ZZ_NF_GAS_MFG_LOT.Result；正式 Query2 匯出時寫回 Pass／Fail，查不到 MFG LOT 時為 null。
    public string? Result { get; init; }

    public string? FailDesc { get; init; }

    public DateTime? QcTime { get; init; }

    public DateTime LastExportedAt { get; init; }
}

public sealed class KanbanImportError
{
    public DateTime? FirstOccurredAt { get; init; }

    public DateTime? LastOccurredAt { get; init; }

    public int OccurrenceCount { get; init; }

    public string? LogicalBatchDate { get; init; }

    public string? Port { get; init; }

    public string? LotNo { get; init; }

    public string? ErrorType { get; init; }

    public string? Message { get; init; }

    public string? SuggestedAction { get; init; }

    public string? QuantPath { get; init; }
}

public sealed class KanbanSnapshot
{
    public KanbanImportCounts Imports { get; init; } = new();

    public IReadOnlyList<KanbanPendingLot> PendingLots { get; init; } = [];

    public IReadOnlyList<KanbanQcLot> QcLots { get; init; } = [];

    public int ImportErrorCount { get; init; }

    public IReadOnlyList<KanbanImportError> ImportErrors { get; init; } = [];
}

public sealed class KanbanBoardResponse
{
    public string Date { get; init; } = string.Empty;

    public string WindowStartDate { get; init; } = string.Empty;

    public int LookbackDays { get; init; }

    public DateTime GeneratedAt { get; init; }

    public KanbanImportCounts Imports { get; init; } = new();

    public KanbanPendingSummary Pending { get; init; } = new();

    public KanbanQcSummary Qc { get; init; } = new();

    public KanbanTodoSummary Todo { get; init; } = new();
}

public sealed class KanbanPendingSummary
{
    public int LotCount { get; init; }

    public IReadOnlyList<KanbanPendingLot> Lots { get; init; } = [];
}

public sealed class KanbanQcCounts
{
    public int Pass { get; init; }

    public int Fail { get; init; }

    // MFG LOT 查不到，或 Result 不是 Pass／Fail。
    public int Other { get; init; }
}

public sealed class KanbanQcSummary
{
    public KanbanQcCounts Day { get; init; } = new();

    public KanbanQcCounts Window { get; init; } = new();

    public IReadOnlyList<KanbanQcLot> DayLots { get; init; } = [];
}

public sealed class KanbanTodoSummary
{
    public int ImportErrorCount { get; init; }

    public IReadOnlyList<KanbanImportError> ImportErrors { get; init; } = [];

    public IReadOnlyList<KanbanQcLot> QcFailLots { get; init; } = [];
}
