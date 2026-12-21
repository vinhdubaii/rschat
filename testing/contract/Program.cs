// Usage: dotnet run -- decode|e2e <scratch dir>
var mode = args.Length > 0 ? args[0] : "";
var dir = args.Length > 1 ? args[1] : Path.GetTempPath();
return mode switch
{
    "decode" => Decode.Run(dir),
    "text" => TextTests.Run(),
    "e2e" => await E2e.Run(dir),
    _ => Usage(),
};

static int Usage()
{
    Console.Error.WriteLine("usage: dotnet run -- decode|text|e2e <scratch dir>");
    return 2;
}
