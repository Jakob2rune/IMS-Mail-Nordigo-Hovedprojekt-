using Microsoft.Data.SqlClient;
using Nordigo.Jobs.SharedKernel;
using Serilog.Events;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text.Json;
using Config = Nordigo.GlobalConfigurationManager.ConfigurationManager;

namespace Nordigo.Jobs.EmailRoutingService;

public static class Program
{
    // shortcut: credentials are hardcoded for testing; move to approved secret storage before production.
    private static readonly string CLIENT_ID = "<REDACTED>";
    private static readonly string CLIENT_SECRET = "<REDACTED>";
    private static readonly string APP_ID = "<REDACTED>";  //imsv3 app id, joink
    private static readonly string FROM_ADDRESS = "<REDACTED>";

    private const string MessageFields = "id,internetMessageId,conversationId,from,sender,toRecipients,ccRecipients,replyTo,subject,body,receivedDateTime,internetMessageHeaders,hasAttachments";

    public static async Task<int> Main(string[] args)
    {
        if (args.Contains("--self-test"))
        {
            await SelfTest.RunAsync();
            return 0;
        }

        Stopwatch timer = Stopwatch.StartNew();
        RoutingQueue? queue = null;
        Exception? failure = null;
        int exitCode = 1;
        RoutingLog.Write(LogEventLevel.Information, "Email routing job started.");
        try
        {
            var clientId = Required(CLIENT_ID, nameof(CLIENT_ID));
            var clientSecret = Required(CLIENT_SECRET, nameof(CLIENT_SECRET));
            var appId = Required(APP_ID, nameof(APP_ID));
            if (!string.IsNullOrWhiteSpace(FROM_ADDRESS))
            {
                if (!MailAddress.TryCreate(FROM_ADDRESS, out var sender))
                {
                    throw new JobConfigurationException("Job setting 'FROM_ADDRESS' must be a single email address.");
                }

                if (sender.Address != FROM_ADDRESS)
                {
                    throw new JobConfigurationException("Job setting 'FROM_ADDRESS' must be a single email address.");
                }
            }

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.Add("Prefer", "IdType=\"ImmutableId\"");
            using var webservices = new HttpClient
            {
                BaseAddress = new Uri(Config.Instance.Configuration.ServiceEndpoints.NordigoWebservices.TrimEnd('/') + "/"),
                Timeout = TimeSpan.FromSeconds(30)
            };
            if (webservices.BaseAddress.IsLoopback)
                await WaitForLocalWebServicesAsync(webservices);

            await using var connection = new SqlConnection(Config.Instance.GetConnectionString("Faelles"));
            await connection.OpenAsync();

            queue = new RoutingQueue(connection, http, webservices, clientId, clientSecret, appId, FROM_ADDRESS);
            exitCode = await queue.ProcessAsync() ? 0 : 1;
        }
        catch (Exception ex)
        {
            failure = ex;
            exitCode = 1;
        }

        (LogEventLevel level, string message) = failure switch
        {
            JobConfigurationException config => (LogEventLevel.Fatal, config.Message),
            SqlException when queue is null => (LogEventLevel.Fatal, "Failed to connect to the routing database."),
            not null => (LogEventLevel.Fatal, "Email routing job terminated unexpectedly."),
            null when exitCode != 0 => (LogEventLevel.Error, "Email routing job completed with errors."),
            _ => (LogEventLevel.Information, "Email routing job completed successfully.")
        };
        RoutingLog.Write(level, message, failure, payload: new
        {
            ExitCode = exitCode,
            DurationMs = timer.ElapsedMilliseconds,
            Processed = queue?.Events.Values.Sum() ?? 0,
            DeferredOrSkipped = queue?.DeferredOrSkipped ?? 0,
            Failed = queue?.Failed ?? 0,
            Events = queue?.Events ?? new Dictionary<int, int> { [90] = 0, [91] = 0 },
            SubscriptionsRenewed = queue?.SubscriptionsRenewed ?? 0
        });
        try
        {
            Logger.CloseAndFlush();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to flush the job log ({ex.GetType().Name}).");
        }
        return exitCode;
    }

    private static async Task WaitForLocalWebServicesAsync(HttpClient webservices)
    {
        using CancellationTokenSource startupTimeout = new(TimeSpan.FromSeconds(30));
        try
        {
            while (true)
            {
                try
                {
                    using HttpResponseMessage response = await webservices.GetAsync(
                        "../swagger/index.html", HttpCompletionOption.ResponseHeadersRead, startupTimeout.Token);
                    if (response.IsSuccessStatusCode)
                        return;

                    throw new JobConfigurationException($"Local WebServices returned HTTP {(int)response.StatusCode} at {webservices.BaseAddress}.");
                }
                catch (HttpRequestException exception) when (exception.HttpRequestError == HttpRequestError.ConnectionError)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(500), startupTimeout.Token);
                }
                catch (HttpRequestException exception)
                {
                    throw new JobConfigurationException($"Cannot connect to local WebServices at {webservices.BaseAddress} ({exception.HttpRequestError}).");
                }
            }
        }
        catch (OperationCanceledException) when (startupTimeout.IsCancellationRequested)
        {
            throw new JobConfigurationException($"Local WebServices did not start at {webservices.BaseAddress} within 30 seconds.");
        }
    }

    internal static async Task AuthenticateAsync(HttpClient graph, string tenant, string clientId, string clientSecret)
    {
        using var login = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        using var auth = await login.PostAsync($"https://login.microsoftonline.com/{Uri.EscapeDataString(tenant)}/oauth2/v2.0/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["scope"] = "https://graph.microsoft.com/.default",
                ["grant_type"] = "client_credentials"
            }));
        auth.EnsureSuccessStatusCode();
        var token = JsonDocument.Parse(await auth.Content.ReadAsStringAsync());
        graph.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.RootElement.GetProperty("access_token").GetString());
    }

    public static string MessageUrl(MailNotification work, string tenant, string mailbox)
    {

        if (!string.Equals(work.TenantId, tenant, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Notification is outside the configured mailbox.");
        }

        if (!string.Equals(work.MailboxId, mailbox, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Notification is outside the configured mailbox.");
        }

        if (string.IsNullOrWhiteSpace(work.MessageId))
        {
            throw new InvalidOperationException("Notification is outside the configured mailbox.");
        }

        return $"https://graph.microsoft.com/v1.0/users/{Uri.EscapeDataString(mailbox)}/messages/{Uri.EscapeDataString(work.MessageId)}" +
            $"?$select={MessageFields}";
    }
    internal static string Required(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new JobConfigurationException($"Missing job setting '{name}'.");
        }

        return value;
    }

    private sealed class JobConfigurationException(string message) : InvalidOperationException(message);
}
public sealed record MailNotification(string TenantId, string MailboxId, string MessageId);

