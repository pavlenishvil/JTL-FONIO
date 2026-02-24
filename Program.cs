using System.Net.Http.Headers;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

// ✅ Root endpoint (ngrok/health check)
app.MapGet("/", () => "Fonio-JTL-Bridge läuft");

// ✅ MAIN endpoint (Fonio calls this)
app.MapPost("/product", async (HttpRequest request) =>
{
    // Read incoming JSON from Fonio
    using var reader = new StreamReader(request.Body);
    var body = await reader.ReadToEndAsync();

    Console.WriteLine("REQUEST FROM FONIO:");
    Console.WriteLine(body);

    // Parse article number / SKU
    string? sku;
    try
    {
        var json = JsonDocument.Parse(body);
        sku = json.RootElement.GetProperty("articleNumber").GetString();
    }
    catch
    {
        return Results.BadRequest(new
        {
            error = "Invalid JSON. Expected: { \"articleNumber\": \"...\" }"
        });
    }

    if (string.IsNullOrWhiteSpace(sku))
    {
        return Results.BadRequest(new
        {
            error = "articleNumber is missing or empty."
        });
    }

    // --------------------------
    // JTL API CONFIG
    // --------------------------
    var baseUrl = "http://185.214.189.202:50883/api/eazybusiness";
    var apiKey = "0b858b02-b89d-4da9-b095-94805a7dc5cd"; // <-- ჩასვი შენი JTL API Key

    // Candidate endpoints (A გზა)
    var endpoints = new[]
    {
        $"/items/{sku}",
        $"/item/{sku}",
        $"/stock/{sku}",
        $"/article/{sku}"
    };

    using var client = new HttpClient();
    client.Timeout = TimeSpan.FromSeconds(10);
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

    foreach (var ep in endpoints)
    {
        var url = baseUrl + ep;

        try
        {
            Console.WriteLine($"Trying JTL endpoint: {url}");

            var res = await client.GetAsync(url);
            var content = await res.Content.ReadAsStringAsync();

            Console.WriteLine($"Status: {(int)res.StatusCode}");
            Console.WriteLine($"Response: {content}");

            if (!res.IsSuccessStatusCode)
                continue;

            // Try parse JSON
            using var doc = JsonDocument.Parse(content);
            var root = doc.RootElement;

            // Try common field names for stock
            // A) "stock"
            if (root.TryGetProperty("stock", out var stockEl) && stockEl.ValueKind == JsonValueKind.Number)
            {
                return Results.Json(new
                {
                    artikelname = sku,
                    lagerbestand = stockEl.GetInt32()
                });
            }

            // B) "lagerbestand"
            if (root.TryGetProperty("lagerbestand", out var lagerEl) && lagerEl.ValueKind == JsonValueKind.Number)
            {
                return Results.Json(new
                {
                    artikelname = sku,
                    lagerbestand = lagerEl.GetInt32()
                });
            }

            // C) Nested example: {"data":{"stock":123}}
            if (root.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Object)
            {
                if (dataEl.TryGetProperty("stock", out var stock2) && stock2.ValueKind == JsonValueKind.Number)
                {
                    return Results.Json(new
                    {
                        artikelname = sku,
                        lagerbestand = stock2.GetInt32()
                    });
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error calling {url}: {ex.Message}");
            // continue to next endpoint
        }
    }

    // If no endpoint worked / stock not found
    return Results.Json(new
    {
        error = "Kein Lagerbestand gefunden",
        sku = sku
    });
});

app.Run();
