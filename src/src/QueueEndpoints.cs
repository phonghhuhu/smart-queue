// Đăng ký trong Program.cs (nhờ người phụ trách file thêm):
//   builder.Services.AddSingleton(TimeProvider.System);
//   builder.Services.AddScoped<TicketTransitions>();
//   builder.Services.AddScoped<QueueDeadlines>();
//   builder.Services.AddHostedService<QueueDeadlineWorker>();
//   (và một lớp cài đặt IQueuePlatform)   app.MapQueueEndpoints();
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
namespace SmartQueue.Server.Modules.Queue;

public sealed record TicketActionDraft(long ExpectedVersion); // TẠM, thay bằng DTO của Contracts

public static class QueueEndpoints
{
    public static IEndpointRouteBuilder MapQueueEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapGet("/desks/{id}/day", async (HttpContext http, string id, IQueuePlatform platform,
            TimeProvider clock, DateOnly? date, string? serviceId, string? status, string? staffId) =>
        {
            if (platform.UserId(http) is null) return TicketTransitions.Error(401, "SESSION_EXPIRED");
            if (!await platform.CanManageDeskAsync(http, id)) return TicketTransitions.Error(403, "FORBIDDEN");
            // Giờ Việt Nam là UTC+7, không có giờ mùa hè.
            var day = date ?? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime.AddHours(7));
            await using var c = await platform.OpenAsync(http.RequestAborted);
            var result = await DeskDayQuery.RunAsync(c, id, day.ToString("yyyy-MM-dd"), serviceId, status, staffId);
            return result is null ? TicketTransitions.Error(404, "NOT_FOUND") : Results.Ok(result);
        });
        Map(api, "start", TicketAction.Start);
        Map(api, "complete", TicketAction.Complete);
        Map(api, "no-show", TicketAction.NoShow);
        return app;
    }

    private static void Map(RouteGroupBuilder api, string path, TicketAction action) =>
        api.MapPost($"/tickets/{{id}}/{path}", (HttpContext http, string id, TicketActionDraft body,
            [FromHeader(Name = "X-Request-Id")] string? requestId, TicketTransitions transitions) =>
            transitions.RunAsync(http, id, action, body.ExpectedVersion, requestId));
}
