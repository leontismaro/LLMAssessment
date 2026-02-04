// See https://aka.ms/new-console-template for more information

using LLMAssessment.Utilities;

if (args.Contains("--smoke", StringComparer.OrdinalIgnoreCase))
    return await SmokeTestRunner.RunAsync();

Console.WriteLine("Hello, World!");
return 0;
