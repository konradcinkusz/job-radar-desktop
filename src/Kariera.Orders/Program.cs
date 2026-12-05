using Kariera.Orders;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(sp => OrdersOptions.From(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<OrderStore>();
builder.Services.AddSingleton<ResendLimiter>();
builder.Services.AddSingleton<ILicenseMailer, NullLicenseMailer>();
// Only the mock provider exists. A real provider is added here as one more case; any other name fails at startup instead of falling back to the mock.
builder.Services.AddSingleton<IPaymentProvider>(sp => sp.GetRequiredService<OrdersOptions>().PaymentProvider.ToLowerInvariant() switch
{
    "mock" => new MockPaymentProvider(sp.GetRequiredService<OrdersOptions>()),
    var other => throw new InvalidOperationException($"Payment provider '{other}' is not implemented (see docs/ORDERS.md)."),
});
builder.Services.AddSingleton<OrderService>();

var app = builder.Build();
app.Services.GetRequiredService<OrdersOptions>().Validate();
app.Services.GetRequiredService<IPaymentProvider>();
if (app.Services.GetRequiredService<OrdersOptions>().WebhookSecret.Length == 0)
    app.Logger.LogWarning("PAYMENT_WEBHOOK_SECRET is not set: every payment webhook will be rejected");

static IResult Error(int status, string code, string message) => Results.Json(new OrderError(code, message), statusCode: status);

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapPost("/v1/orders", async (CreateOrderRequest? body, OrderService orders, CancellationToken ct) =>
{
    try { return Results.Json(await orders.CreateAsync(body ?? new CreateOrderRequest(null, null), ct), statusCode: 201); }
    catch (OrderException e) { return Error(400, e.Code, e.Message); }
});

app.MapGet("/v1/orders/{id}", (string id, OrderService orders) =>
    orders.Get(id) is { } o ? Results.Ok(o) : Error(404, "order_not_found", "Order not found."));

app.MapGet("/v1/orders/{id}/invoice", (string id, OrderService orders) =>
    orders.GetRecord(id) is { Status: OrderStatus.Paid } o
        ? Results.Content(InvoiceRenderer.Render(InvoiceModel.From(o)), "text/html; charset=utf-8")
        : Error(404, "invoice_not_available", "No invoice for this order."));

// The body is read raw: the signature covers the exact bytes. Nothing from the body is logged.
app.MapPost("/v1/payments/webhook", async (HttpRequest req, IPaymentProvider provider, OrderService orders) =>
{
    using var reader = new StreamReader(req.Body, System.Text.Encoding.UTF8);
    var raw = await reader.ReadToEndAsync();
    var headers = req.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
    var result = provider.VerifyAndParseWebhook(raw, headers);
    return result.Status switch
    {
        WebhookStatus.BadSignature => Error(401, "bad_signature", "Signature is not valid."),
        WebhookStatus.Malformed => Error(400, "malformed", "Malformed notification."),
        _ => Results.Ok(new { applied = orders.Apply(result.Event!) }),
    };
}).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(64 * 1024));

app.MapPost("/v1/licenses/resend", async (ResendRequest? body, OrderService orders, CancellationToken ct) =>
{
    try
    {
        return await orders.ResendAsync(body?.Email, ct)
            ? Results.Json(new { status = "accepted" }, statusCode: 202)
            : Error(429, "rate_limited", "Too many requests.");
    }
    catch (OrderException e) { return Error(400, e.Code, e.Message); }
});

app.Run();

public partial class Program;
