using Microsoft.OpenApi.Models;
using Nordigo.Gateway.Endpoints;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Nordigo.Gateway.Swagger;

public sealed class GraphMailNotificationOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.MethodInfo.DeclaringType != typeof(GraphMailNotificationEndpoints))
            return;

        operation.Summary = "Receive Microsoft Graph mail notifications";
        operation.Description = "Microsoft Graph calls this endpoint when new mail arrives. " +
            "companyId selects an active Firma in Faelles. " +
            "Submit a JSON batch matching that company's subscription, tenant, mailbox and clientState.";
        operation.Parameters ??= new List<OpenApiParameter>();
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = "companyId",
            In = ParameterLocation.Query,
            Required = true,
            Description = "Faelles dbo.tblFirma.ID for the company owning the shared mailbox.",
            Schema = new OpenApiSchema { Type = "integer", Format = "int32", Minimum = 1 }
        });
        operation.RequestBody = new OpenApiRequestBody
        {
            Required = false,
            Content =
            {
                ["application/json"] = new OpenApiMediaType
                {
                    Schema = context.SchemaGenerator.GenerateSchema(typeof(GraphMailNotificationEndpoints.NotificationBatch), context.SchemaRepository)
                }
            }
        };
        operation.Security = new List<OpenApiSecurityRequirement> { new() };
    }
}
