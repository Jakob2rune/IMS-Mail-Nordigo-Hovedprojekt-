using System.Net;
using System.Text;
using IMSv3.Application.DTOs.Communications.Email;
using IMSv3.Application.Utilities;
using IMSv3.Domain.Interfaces.Providers;
using IMSv3.Infrastructure.Configurations;
using IMSv3.Infrastructure.Integrations.WebServices.EmailService;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IMSv3.API.Tests.Services
{
    [TestClass]
    public sealed class EmailDeliveryIntegrationTests
    {
        [TestMethod]
        public async Task SendEmail_PartialHttp200_PreservesFailedRecipients()
        {
            using ResponseHandler handler = new(
                HttpStatusCode.OK,
                """{"isPartial":true,"warning":"Partial delivery","failedRecipients":["rejected@example.test"]}""");
            using HttpClient client = new(handler) { BaseAddress = new Uri("https://webservices.example.test/api/") };

            ServiceResult result = await CreateService(client).SendEmailAsync(CreateEmail());

            Assert.AreEqual(ServiceErrorCode.PartialExternalDelivery, result.ErrorCode);
            Assert.IsInstanceOfType<EmailDeliveryResult>(result);
            CollectionAssert.AreEqual(new[] { "rejected@example.test" }, ((EmailDeliveryResult)result).FailedRecipients);
            Assert.AreEqual(1, handler.RequestCount);
        }

        [TestMethod]
        public async Task SendEmail_LegacyBooleanSuccess_RemainsSuccessful()
        {
            using ResponseHandler handler = new(HttpStatusCode.OK, "true");
            using HttpClient client = new(handler) { BaseAddress = new Uri("https://webservices.example.test/api/") };

            ServiceResult result = await CreateService(client).SendEmailAsync(CreateEmail());

            Assert.IsFalse(result.HasError);
            Assert.AreEqual(1, handler.RequestCount);
        }

        [TestMethod]
        public async Task SendEmail_AllRecipientsRejected_RemainsFailure()
        {
            using ResponseHandler handler = new(
                HttpStatusCode.InternalServerError,
                """{"isPartial":false,"failedRecipients":["accepted@example.test","rejected@example.test"]}""");
            using HttpClient client = new(handler) { BaseAddress = new Uri("https://webservices.example.test/api/") };

            ServiceResult result = await CreateService(client).SendEmailAsync(CreateEmail());

            Assert.AreEqual(ServiceErrorCode.ExternalServiceError, result.ErrorCode);
            Assert.HasCount(2, ((EmailDeliveryResult)result).FailedRecipients);
            Assert.AreEqual(1, handler.RequestCount);
        }

        private static EmailDto CreateEmail() => new()
        {
            From = "sender@example.test",
            To = "accepted@example.test",
            Cc = "rejected@example.test",
            Subject = "Subject",
            Body = "Body",
            SendInstantly = true
        };

        private static EmailService CreateService(HttpClient client) => new(
            new ClientFactory(client),
            new TestTenantProvider(),
            Options.Create(new EmailSettings { AppId = "test-app" }),
            NullLogger<EmailService>.Instance);

        private sealed class ClientFactory(HttpClient client) : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) => client;
        }

        private sealed class TestTenantProvider : ITenantProvider
        {
            public string ConnectionString => string.Empty;
            public string Tenant { get; private set; } = "test_nordigo";
            public void SetTenant(string tenant) => Tenant = tenant;
        }

        private sealed class ResponseHandler(HttpStatusCode statusCode, string body) : HttpMessageHandler
        {
            public int RequestCount { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                RequestCount++;
                return Task.FromResult(
                    new HttpResponseMessage(statusCode) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
            }
        }
    }
}
