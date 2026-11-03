using CryBits.Client.Composition;
using CryBits.Client.Host;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);

ApplyCommandLine(builder.Configuration, args);

// Fail fast: a missing content service, token, or certificate trust decision never reaches the first frame.
_ = builder.Configuration.ValidateClientOptions();

builder.Services.AddCryBitsClient(builder.Configuration);
builder.Services.AddCryBitsClientHost();

builder.AddClientLogging();

await builder.Build().RunAsync();

static void ApplyCommandLine(IConfigurationManager configuration, string[] args)
{
    var overrides = new Dictionary<string, string?>(StringComparer.Ordinal);

    for (var index = 0; index < args.Length; index++)
    {
        switch (args[index])
        {
            case "--connect" when index + 1 < args.Length:
                index++;
                ApplyConnect(overrides, args[index]);
                break;

            case "--content" when index + 1 < args.Length:
                index++;
                overrides[$"{ClientCompositionOptions.SectionName}:Content:Address"] = args[index];
                break;

            case "--content-token-file" when index + 1 < args.Length:
                index++;
                overrides[$"{ClientCompositionOptions.SectionName}:Content:TokenFile"] = args[index];
                break;

            case "--certificate" when index + 1 < args.Length:
                index++;
                overrides[$"{ClientCompositionOptions.SectionName}:Connection:ServerCertificateFingerprint"] = args[index];
                break;

            case "--cache" when index + 1 < args.Length:
                index++;
                overrides[$"{ClientCompositionOptions.SectionName}:Content:CacheDirectory"] = args[index];
                break;

            case "--headless":
                overrides[$"{ClientCompositionOptions.SectionName}:Host:Headless"] = "true";
                overrides[$"{ClientCompositionOptions.SectionName}:Shell:ShowWindow"] = "false";
                break;

            case "--offline":
                overrides[$"{ClientCompositionOptions.SectionName}:Offline"] = "true";
                break;

            default:
                break;
        }
    }

    if (overrides.Count > 0)
    {
        configuration.AddInMemoryCollection(overrides);
    }
}

static void ApplyConnect(IDictionary<string, string?> overrides, string value)
{
    string host = value;
    var port = 7777;

    var separator = value.LastIndexOf(':');
    if (separator > 0 && int.TryParse(value[(separator + 1)..], out int parsed) && parsed is > 0 and <= 65_535)
    {
        host = value[..separator];
        port = parsed;
    }

    overrides[$"{ClientCompositionOptions.SectionName}:Connection:Host"] = host;
    overrides[$"{ClientCompositionOptions.SectionName}:Connection:Port"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
