using NightRacer.Smoke;

// Dependency-free smoke tests: exit code 0 = all passed, 1 = a check failed.
// NIGHTRACER_SMOKE_FORCE_FAIL=1 forces a failure (used to verify scripts propagate non-zero exit codes).
var failures = 0;

void Check(string name, bool ok)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}");
    if (!ok)
    {
        failures++;
    }
}

var oneToTen = Enumerable.Range(1, 10).Select(i => (double)i).ToArray();
Check("p50 of 1..10 is 5", FrameStats.Percentile(oneToTen, 50) == 5);
Check("p95 of 1..10 is 10", FrameStats.Percentile(oneToTen, 95) == 10);
Check("p100 is max", FrameStats.Percentile(new[] { 3.0, 9.0, 1.0 }, 100) == 9);
Check("unsorted input handled", FrameStats.Percentile(new[] { 30.0, 10.0, 20.0 }, 50) == 20);

try
{
    FrameStats.Percentile(Array.Empty<double>(), 50);
    Check("empty input throws", false);
}
catch (ArgumentException)
{
    Check("empty input throws", true);
}

if (Environment.GetEnvironmentVariable("NIGHTRACER_SMOKE_FORCE_FAIL") == "1")
{
    Check("forced failure", false);
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;
