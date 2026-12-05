using System.Diagnostics;
using System.Globalization;
using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Gateway.Client;

namespace Kariera.Evals;

/// <summary>One step call as the harness saw it. <see cref="Reply"/> stays in memory for the JSON probe and is never written to a report.</summary>
public sealed record CallRecord(
    string Unit, string Step, string Model, int InputTokens, int OutputTokens, long ChargedBefore, long ChargedAfter, bool Ok, string? Error, long LatencyMs, string Reply)
{
    /// <summary>Grosze charged by this call: the difference of the proxy's cumulative <c>ChargedGrosze</c>. The proxy rounds the cumulative value up, so one call reads 0 or more than its true cost; sums over many calls are right to within one grosz per licence.</summary>
    public long CreditsDelta => Math.Max(0, ChargedAfter - ChargedBefore);
}

/// <summary>Provider prices, USD per million tokens, the same format as the proxy's <c>PRICES</c> (<c>model:inUsd:outUsd,...</c>). Defaults mirror the proxy defaults and are assumptions: pass the real list.</summary>
public sealed class PriceTable
{
    public const decimal DefaultUsdPln = 4.0m;
    private readonly Dictionary<string, (decimal In, decimal Out)> _prices = new(StringComparer.Ordinal)
    {
        ["claude-haiku-5-5"] = (1m, 5m), ["claude-sonnet-5-5"] = (3m, 15m), ["fake-cheap"] = (1m, 5m), ["fake-strong"] = (3m, 15m),
    };

    public decimal UsdPln { get; init; } = DefaultUsdPln;
    public (decimal In, decimal Out) Fallback { get; init; } = (3m, 15m);

    public static PriceTable Parse(string? spec, decimal usdPln = DefaultUsdPln)
    {
        var t = new PriceTable { UsdPln = usdPln };
        foreach (var part in (spec ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var f = part.Split(':');
            if (f.Length == 3 && decimal.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var i) && decimal.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var o))
                t._prices[f[0]] = (i, o);
        }
        return t;
    }

    public (decimal In, decimal Out) PriceFor(string model) => _prices.TryGetValue(model, out var p) ? p : Fallback;

    /// <summary>Cost of one call in grosze, from tokens and configured prices (fractional, not rounded).</summary>
    public double Grosze(string model, int inputTokens, int outputTokens)
    {
        var p = PriceFor(model);
        return (double)((inputTokens * p.In + outputTokens * p.Out) / 1_000_000m * UsdPln * 100m);
    }
}

/// <summary>
/// Decorator over any <see cref="IGatewayClient"/> that records every call: tokens, model, credits before and after (read from <see cref="StepResponse.Credits"/>),
/// latency and the reply. When the balance is exhausted it can ask <see cref="Rotate"/> for the next licence and retry once.
/// </summary>
public sealed class MeteredGateway(IGatewayClient inner) : IGatewayClient
{
    private readonly List<CallRecord> _calls = [];
    private long? _charged;

    public IReadOnlyList<CallRecord> Calls => _calls;

    /// <summary>Label of the work unit in progress (for example <c>extract:cv-01</c>); copied into every record.</summary>
    public string Unit { get; set; } = "";

    /// <summary>Called when the proxy answers credits_exhausted; returns true when another licence is now active.</summary>
    public Func<CancellationToken, Task<bool>>? Rotate { get; set; }

    public bool CreditsExhausted { get; private set; }

    /// <summary>Pause before every call (milliseconds), to stay under the proxy's per-licence rate limit.</summary>
    public int DelayMs { get; set; }

    public async Task<StepResponse> RunStepAsync(StepRequest request, CancellationToken ct = default)
    {
        if (DelayMs > 0) await Task.Delay(DelayMs, ct);
        for (var attempt = 0; ; attempt++)
        {
            _charged ??= (await inner.GetLicenseAsync(ct)).Credits.ChargedGrosze;
            var before = _charged.Value;
            var sw = Stopwatch.StartNew();
            try
            {
                var r = await inner.RunStepAsync(request, ct);
                _charged = r.Credits.ChargedGrosze;
                _calls.Add(new(Unit, request.StepId, r.Model, r.Usage.InputTokens, r.Usage.OutputTokens, before, r.Credits.ChargedGrosze, true, null, sw.ElapsedMilliseconds, r.Text));
                return r;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                if (e is CreditsExhaustedException && Rotate is not null && attempt == 0 && await Rotate(ct))
                {
                    _charged = null; // new licence: read its balance before the retry
                    continue;
                }
                if (e is CreditsExhaustedException) CreditsExhausted = true;
                var code = e is GatewayException g ? g.Code : e.GetType().Name;
                _calls.Add(new(Unit, request.StepId, "", 0, 0, before, before, false, code, sw.ElapsedMilliseconds, ""));
                throw;
            }
        }
    }

    public Task<LicenseStatus> GetLicenseAsync(CancellationToken ct = default) => inner.GetLicenseAsync(ct);
}
