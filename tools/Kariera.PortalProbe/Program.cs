namespace Kariera.PortalProbe;

public static class Program
{
    public static int Main(string[] args) => ProbeCli.Run(args, Console.Out, Console.Error);
}
