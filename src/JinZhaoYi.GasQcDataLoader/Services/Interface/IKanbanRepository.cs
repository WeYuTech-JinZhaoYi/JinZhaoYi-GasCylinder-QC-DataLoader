using JinZhaoYi.GasQcDataLoader.DataModels;

namespace JinZhaoYi.GasQcDataLoader.Services.Interface;

public interface IKanbanRepository
{
    // 唯讀：當日匯入筆數只看 date 當天；待計算、QC 判定、匯入錯誤看 [windowStart, date] 區間。
    Task<KanbanSnapshot> GetSnapshotAsync(
        DateTime date,
        DateTime windowStart,
        CancellationToken cancellationToken);
}
