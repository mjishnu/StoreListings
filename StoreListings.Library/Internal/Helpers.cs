using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace StoreListings.Library.Internal;

public static class JsonExtensions
{
    public static bool TryGetPayloadArray(this JsonElement root, string arrayName, out JsonElement array)
    {
        if (
            root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("Payload", out var payload)
            && payload.ValueKind == JsonValueKind.Object
            && payload.TryGetProperty(arrayName, out array)
            && array.ValueKind == JsonValueKind.Array
        )
        {
            return true;
        }
        array = default;
        return false;
    }

    public static string GetStringSafe(this JsonElement element, string propName)
    {
        if (
            element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propName, out var prop)
            && prop.ValueKind == JsonValueKind.String
        )
        {
            var value = prop.GetString();
            if (value is not null)
            {
                return value;
            }
        }
        return string.Empty;
    }

    public static long GetLongSafe(this JsonElement element, string propName)
    {
        if (
            element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propName, out var prop)
            && prop.ValueKind == JsonValueKind.Number
        )
        {
            return prop.GetInt64();
        }
        return 0;
    }

    public static int GetIntSafe(this JsonElement element, string propName)
    {
        if (
            element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propName, out var prop)
            && prop.ValueKind == JsonValueKind.Number
        )
        {
            return prop.GetInt32();
        }
        return 0;
    }

    public static double GetDoubleSafe(this JsonElement element, string propName)
    {
        if (
            element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propName, out var prop)
            && prop.ValueKind == JsonValueKind.Number
        )
        {
            return prop.GetDouble();
        }
        return 0;
    }

    public static bool GetBoolSafe(this JsonElement element, string propName)
    {
        if (
            element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propName, out var prop)
        )
        {
            if (prop.ValueKind == JsonValueKind.True)
                return true;
            if (prop.ValueKind == JsonValueKind.False)
                return false;
        }
        return false;
    }

    public static JsonElement GetPropertySafe(this JsonElement element, string propName)
    {
        if (
            element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propName, out var prop)
        )
        {
            return prop;
        }
        return default;
    }

    public static JsonElement? GetFirstArrayElementOrNull(this JsonElement element, string propName)
    {
        if (
            element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propName, out var prop)
            && prop.ValueKind == JsonValueKind.Array
            && prop.GetArrayLength() > 0
        )
        {
            return prop[0];
        }
        return null;
    }

    public static JsonElement GetArraySafe(this JsonElement element, string propName)
    {
        if (
            element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propName, out var prop)
            && prop.ValueKind == JsonValueKind.Array
        )
        {
            return prop;
        }
        return JsonDocument.Parse("[]").RootElement;
    }
}

internal static class Helpers
{
    private static readonly DynamicWebProxy _dynamicProxy = new();
    private static readonly HttpClient _storeHttpClient = CreateStoreHttpClient();
    private static readonly HttpClient _fe3HttpClient = CreateFE3HttpClient();

    public static IWebProxy SharedProxy => _dynamicProxy;

    public static IWebProxy? Proxy
    {
        get => _dynamicProxy.InnerProxy;
        set => _dynamicProxy.InnerProxy = value;
    }

    public static HttpClient GetStoreHttpClient() => _storeHttpClient;

    public static HttpClient GetFE3StoreHttpClient() => _fe3HttpClient;

    /// <summary>
    /// Full names of the app packages inside a bundle, from <c>content.bundledPackages</c> in an
    /// applicability blob; empty for non-bundles.
    /// </summary>
    public static IReadOnlyList<string> GetBundledPackages(JsonElement applicabilityBlob) =>
        applicabilityBlob.ValueKind == JsonValueKind.Object
        && applicabilityBlob.TryGetProperty("content.bundledPackages", out JsonElement bundled)
        && bundled.ValueKind == JsonValueKind.Array
            ? bundled.EnumerateArray().Select(p => p.GetString()).OfType<string>().ToList()
            : [];

    /// <summary>
    /// Highest version among a bundle's <c>content.bundledPackages</c> in an applicability blob,
    /// or null for non-bundles. A bundle's own version is arbitrary (Groove shipped 2019.x bundles
    /// holding 10.x packages); Windows registers and compares the bundled packages' version.
    /// </summary>
    public static Version? GetBundledPackageVersion(JsonElement applicabilityBlob)
    {
        Version? best = null;
        foreach (string package in GetBundledPackages(applicabilityBlob))
        {
            // Package full name: Name_Version_Arch_ResourceId_PublisherId
            string[] parts = package.Split('_');
            if (
                parts.Length > 1
                && Version.TryParse(parts[1], null, out Version v)
                && (best is null || v > best.Value)
            )
                best = v;
        }
        return best;
    }

    private static SocketsHttpHandler CreateHandler()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            UseProxy = true,
            Proxy = _dynamicProxy,
        };

        return handler;
    }

    private static HttpClient CreateStoreHttpClient()
    {
        var handler = CreateHandler();
        // The Store gzips its error replies even when the request doesn't ask for it.
        handler.AutomaticDecompression = DecompressionMethods.All;
        var client = new HttpClient(handler);
        client.DefaultRequestHeaders.Accept.Clear();
        client.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("*/*")
        );
        client.DefaultRequestHeaders.Add("User-Agent", "WindowsStore/22512.1401.1101.0");
        client.DefaultRequestHeaders.Add("MS-CV", CorrelationVector.Increment());
        client.DefaultRequestHeaders.Add("OSIsGenuine", "True");
        client.DefaultRequestHeaders.Add("OSIsSMode", "False");
        return client;
    }

    private static HttpClient CreateFE3HttpClient()
    {
        var client = new HttpClient(CreateHandler());
        client.DefaultRequestHeaders.Add(
            "User-Agent",
            "Windows-Update-Agent/10.0.10011.16384 Client-Protocol/2.1"
        );
        client.DefaultRequestHeaders.Connection.Add("keep-alive");
        return client;
    }

    /// <summary>The Store's own error message (its first line), or the status code if it sent none.</summary>
    public static async Task<Exception> ReadApiErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string message = string.Empty;
        try
        {
            using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            message = body.RootElement.GetStringSafe("message").Split('\r', '\n')[0];
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or IOException or InvalidDataException) { }
        return new Exception(message.Length > 0 ? message : $"API Error {response.StatusCode}");
    }

    public static string ToBase64Url(string input)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(input);
        var base64 = Convert.ToBase64String(bytes);
        return base64.Replace('+', '-').Replace('/', '_').Replace("=", "");
    }

    public static string GenerateRandomString(int length)
    {
        const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        var stringChars = new char[length];

        var randomBytes = new byte[length];
        RandomNumberGenerator.Fill(randomBytes);

        for (int i = 0; i < stringChars.Length; i++)
        {
            stringChars[i] = chars[randomBytes[i] % chars.Length];
        }

        return new string(stringChars);
    }

    public static List<Card> GetCards(JsonElement cardsElement)
    {
        return cardsElement
            .EnumerateArray()
            .Select(card =>
            {
                // 1. Image Selection Logic
                var imagesElement = card.GetPropertySafe("Images");
                var images =
                    imagesElement.ValueKind == JsonValueKind.Array
                        ? imagesElement.EnumerateArray()
                        : Enumerable.Empty<JsonElement>();

                // Try to find the last 300x300 image, fallback to the first image available
                var targetImage = images
                    .LastOrDefault(img => img.GetIntSafe("Height") == 300 && img.GetIntSafe("Width") == 300);

                // If LastOrDefault returns default (Undefined), fallback to the first image
                if (targetImage.ValueKind == JsonValueKind.Undefined)
                {
                    targetImage = images.FirstOrDefault();
                }

                // 2. Background Color Logic
                string bgColor = targetImage.GetStringSafe("BackgroundColor");
                if (!bgColor.StartsWith('#'))
                {
                    bgColor = "Transparent";
                }

                // 3. Installer Type Logic
                string installerTypeStr = card.GetPropertySafe("Installer").GetStringSafe("Type");
                if (string.IsNullOrEmpty(installerTypeStr))
                {
                    installerTypeStr = card.GetStringSafe("InstallerType");
                }
                var installerType = installerTypeStr switch
                {
                    "WindowsUpdate" => InstallerType.Packaged,
                    "WPM" or "DirectInstall" => InstallerType.Unpackaged,
                    _ => InstallerType.Unknown,
                };

                // 4. Construct Card
                return new Card(
                    card.GetStringSafe("ProductId"),
                    card.GetStringSafe("Title"),
                    card.GetStringSafe("DisplayPrice"),
                    card.GetDoubleSafe("AverageRating"),
                    installerType,
                    new Image(
                        targetImage.GetStringSafe("Url"),
                        bgColor,
                        targetImage.GetIntSafe("Height"),
                        targetImage.GetIntSafe("Width")
                    )
                );
            })
            .ToList();
    }

    public static (string Short, string Full) ProcessDescriptions(JsonElement? payload)
    {
        string shortDesc = payload?.GetStringSafe("ShortDescription") ?? string.Empty;
        string fullDesc = string.Empty;

        string? desc1 = payload?.GetStringSafe("Description");
        string? desc2 = payload?.GetStringSafe("ProductDescription");

        if (!string.IsNullOrEmpty(desc1))
        {
            fullDesc = desc1;
        }
        else if (!string.IsNullOrEmpty(desc2))
        {
            fullDesc = desc2;
        }

        if (string.IsNullOrEmpty(shortDesc) && !string.IsNullOrEmpty(fullDesc))
        {
            int limitIndex = fullDesc.IndexOf("\r\n");

            if (limitIndex == -1)
                limitIndex = fullDesc.IndexOf('\n');

            if (limitIndex == -1)
            {
                int periodIndex = fullDesc.IndexOf('.');

                if (periodIndex != -1)
                    limitIndex = periodIndex + 1;
            }

            if (limitIndex != -1)
            {
                shortDesc = fullDesc[..limitIndex];
            }
        }

        return (shortDesc, fullDesc);
    }
}
