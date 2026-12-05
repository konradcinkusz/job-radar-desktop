namespace Kariera.Shell.Logic;

/// <summary>Names of the cross-process objects that make the app single-instance. The <c>Local\</c> prefix scopes them to the Windows session, so two users on one PC can each run the app.</summary>
public static class SingleInstanceNames
{
    public const string Mutex = @"Local\Kariera.Shell.SingleInstance.v1";
    public const string ActivateEvent = @"Local\Kariera.Shell.Activate.v1";
}
