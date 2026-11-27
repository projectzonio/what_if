using NightRacer.Physics.Harness;

try
{
    HarnessOptions options = Runner.ParseArgs(args);
    return Runner.Execute(options, Console.Out, Console.Error);
}
catch (RefusedInputException ex)
{
    Console.Error.WriteLine("REFUSED: " + ex.Message);
    Console.Error.WriteLine("Run with --help for usage.");
    return Runner.ExitRefused;
}
