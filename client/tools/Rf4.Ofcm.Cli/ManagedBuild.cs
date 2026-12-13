#if !PLAYER
using System.Diagnostics;

// Only the explicit build command may invoke MSBuild. Project targets can run arbitrary code.
internal static class ManagedBuild
{
    public static void Compile(string input, string stage)
    {
        var project = input;
        if (Directory.Exists(input))
        {
            var projects = Directory.EnumerateFiles(input, "*.csproj").Take(2).ToArray();
            if (projects.Length != 1)
                throw new ArgumentException("Expected one .csproj in the directory. Specify the project file explicitly.");
            project = projects[0];
        }
        if (!File.Exists(project) || !Path.GetExtension(project).Equals(".csproj", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected a trusted C# project (.csproj).");

        var sdk = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
        if (!File.Exists(Path.Combine(sdk, "ref", "net6.0", "Rf4.Ofcm.Api.dll")))
            throw new FileNotFoundException("Use the complete OFCM SDK with ref/net6.0/Rf4.Ofcm.Api.dll.");

        var start = new ProcessStartInfo(DotnetHost())
        {
            WorkingDirectory = Path.GetDirectoryName(project)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
            ArgumentList = { "build", project, "-c", "Release", "-f", "net6.0", "--output", stage,
                "--nologo", "-p:DebugType=None", "-p:DebugSymbols=false" }
        };
        start.Environment["OFCM_SDK_ROOT"] = sdk;
        start.Environment["OfcmSdkRoot"] = sdk;
        using var process = Process.Start(start) ?? throw new IOException("Cannot start the .NET SDK.");
        // Reserve stdout for the package report, even when a project writes build messages.
        while (process.StandardOutput.ReadLine() is { } line) Console.Error.WriteLine(line);
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"dotnet build failed ({process.ExitCode}). See compiler diagnostics on stderr.");
    }

    private static string DotnetHost()
    {
        // A 32-bit runtime without an SDK can precede the x64 SDK on PATH.
        foreach (var root in new[] { Environment.GetEnvironmentVariable("DOTNET_ROOT_X64"),
            Environment.GetEnvironmentVariable("DOTNET_ROOT"), Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.ProgramFiles), "dotnet") })
        {
            if (string.IsNullOrEmpty(root)) continue;
            var host = Path.Combine(root, "dotnet.exe");
            if (File.Exists(host) && Directory.Exists(Path.Combine(root, "sdk"))) return host;
        }
        return "dotnet";
    }
}
#endif
