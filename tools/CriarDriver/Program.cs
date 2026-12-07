using Perialls;

// Lê um arquivo de gravação e escreve o driver JSON na saída. Avisos e erros vão para o stderr.
//   dotnet run --project tools/CriarDriver -- gravacao.json > drivers/minha-marca.json
if (args.Length != 1)
{
    Console.Error.WriteLine("Uso: dotnet run --project tools/CriarDriver -- gravacao.json");
    return 2;
}

try
{
    var result = DriverCreator.Create(DriverCreator.ReadRecording(File.ReadAllText(args[0])));
    foreach (var warning in result.Warnings)
        Console.Error.WriteLine("Aviso: " + warning);
    Console.WriteLine(result.Json);
    return 0;
}
catch (DriverException ex)
{
    Console.Error.WriteLine("Erro: " + ex.Message);
    return 1;
}
