using Kariera.Contracts;
using Kariera.Core.Abstractions;

namespace Kariera.Core.Testing;

/// <summary>Scriptable <see cref="IGatewayClient"/> for tests: returns the text produced by <paramref name="respond"/> and records the requests.</summary>
public sealed class FakeGateway(Func<StepRequest, string> respond) : IGatewayClient
{
    public List<StepRequest> Requests { get; } = [];

    public Task<StepResponse> RunStepAsync(StepRequest request, CancellationToken ct = default)
    {
        Requests.Add(request);
        return Task.FromResult(new StepResponse(respond(request), new TokenUsage(10, 10), new CreditsInfo(4_000, 5_000, 0), "fake", request.RequestId ?? "fake"));
    }

    public Task<LicenseStatus> GetLicenseAsync(CancellationToken ct = default) =>
        Task.FromResult(new LicenseStatus("fake", true, null, new CreditsInfo(4_000, 5_000, 0)));
}
