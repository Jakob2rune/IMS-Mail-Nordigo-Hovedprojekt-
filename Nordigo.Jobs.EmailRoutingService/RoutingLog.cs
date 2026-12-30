using Microsoft.Data.SqlClient;
using Nordigo.Jobs.SharedKernel;
using Serilog.Events;
using System.Text.Json;
using System.Runtime.ExceptionServices;

namespace Nordigo.Jobs.EmailRoutingService;

internal static class RoutingLog
{
    private static readonly Guid CorrelationId = Guid.NewGuid();

    public static void Write(LogEventLevel level, string message, Exception? error = null, string? profile = null, RoutingEvent? item = null, object? payload = null)
    {
        try
        {
            LoggerData data = new()
            {
                CorrelationId = CorrelationId,
                AssemblyName = typeof(Program).Assembly.GetName().Name,
                Profile = item?.Company ?? profile,
                Reference = item is null ? null : "EventQueue",
                ReferenceId = item?.Id.ToString(),
                Payload = payload is null ? null : JsonSerializer.Serialize(payload)
            };

            Exception? diagnostic = error switch
            {
                null => null,
                SqlException sql => new Exception($"SQL error {sql.Number}, line {sql.LineNumber}."),
                HttpRequestException http when http.StatusCode.HasValue => new Exception($"HTTP {(int)http.StatusCode.Value}."),
                _ => new Exception($"{error.GetType().Name} in {error.TargetSite?.Name}.")
            };
            if (diagnostic is not null && error?.StackTrace is string trace)
                ExceptionDispatchInfo.SetRemoteStackTrace(diagnostic, trace);

            Logger.SetupLogData(data).Write(level, diagnostic, message);
        }
        catch (Exception failure)
        {
            Console.Error.WriteLine($"Logging failed ({failure.GetType().Name}). {CorrelationId} {level}: {message} {error?.GetType().Name} Profile={item?.Company ?? profile} Event={item?.Id}");
        }
    }
}
