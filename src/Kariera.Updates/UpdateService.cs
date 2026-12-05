namespace Kariera.Updates;

/// <summary>
/// What the host talks to. Keeps the last check result. <see cref="InstallAsync"/> refuses without <c>confirmed</c> (the user's explicit click), re-checks the manifest
/// (never trusts a stale result), downloads and verifies the installer and only then launches it. Nothing is ever started automatically.
/// </summary>
public sealed class UpdateService(UpdateOptions options, UpdateChecker checker, InstallerDownloader downloader, IInstallerLauncher launcher)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile UpdateCheckResult? _last;

    public bool Enabled => options.Enabled;
    public SemVer Installed => checker.Installed;

    public UpdateCheckResult Status => _last ?? (options.Enabled ? new(UpdateState.NotChecked, checker.Installed, null, null) : UpdateCheckResult.Disabled(checker.Installed));

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return _last = await checker.CheckAsync(ct); }
        finally { _gate.Release(); }
    }

    public async Task InstallAsync(bool confirmed, CancellationToken ct = default)
    {
        if (!confirmed) throw new UpdateException(UpdateErrors.ConfirmationRequired);
        if (!options.Enabled) throw new UpdateException(UpdateErrors.Disabled);
        await _gate.WaitAsync(ct);
        try
        {
            var result = _last = await checker.CheckAsync(ct);
            if (result.State is UpdateState.Rejected or UpdateState.Failed) throw new UpdateException(result.ErrorCode!);
            if (result.State != UpdateState.Available || result.Manifest is null) throw new UpdateException(UpdateErrors.NotAvailable);
            var path = await downloader.DownloadAsync(result.Manifest, ct);
            await launcher.LaunchAsync(path, ct);
        }
        finally { _gate.Release(); }
    }
}
