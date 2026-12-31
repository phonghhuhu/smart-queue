using System.Data.Common;
using Microsoft.AspNetCore.Http;
namespace SmartQueue.Server.Modules.Queue;

// Phần dùng chung do GR1/GR4 cung cấp. TẠM khai báo để nhóm nối vào code thật.
public interface IQueuePlatform
{
    Task<DbConnection> OpenAsync(CancellationToken ct);
    string? UserId(HttpContext http);
    Task<bool> CanManageDeskAsync(HttpContext http, string deskId);   // phụ trách quầy hoặc admin
    Task<Receipt?> FindReceiptAsync(DbTransaction tx, string userId, string requestId);
    Task SaveReceiptAsync(DbTransaction tx, string userId, string requestId, Receipt receipt);
    Task RecordAsync(DbTransaction tx, string actor, string action, string targetId, string? requestId); // audit + revision
    Task PublishAsync(string deskId);                                 // chỉ gọi sau commit
}

public sealed record Receipt(string Fingerprint, string Json);
