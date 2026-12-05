using Kariera.Host.Services;

namespace Kariera.Host.Composition;

/// <summary>Computes the wizard state from the services (licence, consent, interview, contact details, CV, facts); owns no data of its own.</summary>
public sealed class OnboardingService(ILicenseService license, ISettingsService settings, IProfileService profile, IFactsService facts, IContactService contact)
{
    public async Task<OnboardingState> GetAsync(CancellationToken ct)
    {
        var lic = await license.GetAsync(ct);
        var consent = await settings.GetConsentAsync(ct);
        var interview = await profile.GetInterviewAsync(ct);
        var sources = await profile.ListSourcesAsync(ct);
        var contactState = await contact.GetAsync(ct);
        var contactDecided = contactState.Saved || contactState.Skipped;
        var pending = (await facts.ListAsync(FactStatus.Proposed, ct)).Count;
        // Without a CV the interview itself is the source ("from scratch").
        var cvAdded = sources.Count > 0 || (interview.FromScratch && interview.Completed);
        var next = !lic.Activated ? "license"
            : !consent.AiProcessing ? "consent"
            : !interview.Completed ? "interview"
            : !contactDecided ? "contact" // before the CV, so the CV import already masks the user's own details
            : !cvAdded ? "cv"
            : pending > 0 ? "facts"
            : "done";
        return new OnboardingState(lic.Activated, consent.AiProcessing, interview.Completed, cvAdded, pending, next == "done", next, contactDecided);
    }
}
