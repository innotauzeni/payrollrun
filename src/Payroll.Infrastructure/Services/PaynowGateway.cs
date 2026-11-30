using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Payroll.Application.Features;

namespace Payroll.Infrastructure.Services;

/// <summary>The connection to Paynow, held once for the whole application. Tests put their own handler in.</summary>
public sealed class PaynowTransport
{
    public HttpClient Http { get; }
    public PaynowTransport() : this(new HttpClientHandler { AllowAutoRedirect = false }) { }
    public PaynowTransport(HttpMessageHandler handler) => Http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
}

/// <summary>
/// Paynow (paynow.co.zw). Settings: Paynow:IntegrationId, Paynow:IntegrationKey and App:PublicUrl, kept in user secrets or the
/// environment. The integration decides the currency the amount is charged in.
/// </summary>
public sealed class PaynowGateway : IPaymentGateway
{
    private readonly PaynowTransport _transport;
    private readonly IConfiguration _config;

    public PaynowGateway(PaynowTransport transport, IConfiguration config) { _transport = transport; _config = config; }

    private string Id => _config["Paynow:IntegrationId"] ?? "";
    private string Key => _config["Paynow:IntegrationKey"] ?? "";
    private Uri Base => new(_config["Paynow:BaseUrl"] is { Length: > 0 } u ? u : "https://www.paynow.co.zw");
    private string PublicUrl => (_config["App:PublicUrl"] ?? "").TrimEnd('/');

    public bool IsConfigured => Id.Length > 0 && Key.Length > 0 && PublicUrl.Length > 0;

    /// <summary>Upper-case SHA-512 of all the values in order followed by the integration key, as Paynow specifies.</summary>
    public static string Hash(IEnumerable<string> values, string key) =>
        Convert.ToHexString(SHA512.HashData(Encoding.UTF8.GetBytes(string.Concat(values) + key)));

    private bool Signed(IReadOnlyList<KeyValuePair<string, string>> fields)
    {
        var given = Value(fields, "hash");
        if (given.Length == 0 || Key.Length == 0) return false;
        var expected = Hash(fields.Where(f => !f.Key.Equals("hash", StringComparison.OrdinalIgnoreCase)).Select(f => f.Value), Key);
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given.ToUpperInvariant()));
    }

    private static string Value(IReadOnlyList<KeyValuePair<string, string>> fields, string name) =>
        fields.FirstOrDefault(f => f.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value ?? "";

    private static List<KeyValuePair<string, string>> Decode(string body) =>
        body.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2))
            .Select(p => new KeyValuePair<string, string>(Uri.UnescapeDataString(p[0].Replace('+', ' ')), Uri.UnescapeDataString((p.Length > 1 ? p[1] : "").Replace('+', ' ')))).ToList();

    /// <summary>Only ever call Paynow itself, over a secure connection.</summary>
    private bool Ours(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && u.Host.Equals(Base.Host, StringComparison.OrdinalIgnoreCase);

    public async Task<GatewayStart> StartAsync(string reference, decimal amount, string email, string description, CancellationToken ct)
    {
        if (!IsConfigured) return new GatewayStart(false, null, null, "Paynow is not set up.");
        var fields = new List<KeyValuePair<string, string>>
        {
            new("id", Id), new("reference", reference), new("amount", amount.ToString("0.00", CultureInfo.InvariantCulture)), new("additionalinfo", description),
            new("returnurl", $"{PublicUrl}/app/billing"), new("resulturl", $"{PublicUrl}/api/v1/billing/paynow/result"), new("authemail", email),
            new("status", "Message"),
        };
        fields.Add(new("hash", Hash(fields.Select(f => f.Value), Key)));
        try
        {
            using var response = await _transport.Http.PostAsync(new Uri(Base, "/interface/initiatetransaction"), new FormUrlEncodedContent(fields), ct);
            var body = Decode(await response.Content.ReadAsStringAsync(ct));
            if (!Value(body, "status").Equals("Ok", StringComparison.OrdinalIgnoreCase))
                return new GatewayStart(false, null, null, Value(body, "error") is { Length: > 0 } e ? $"Paynow: {e}" : "Paynow refused the payment.");
            if (!Signed(body)) return new GatewayStart(false, null, null, "Paynow's answer failed its signature check.");
            var browser = Value(body, "browserurl");
            var poll = Value(body, "pollurl");
            return Ours(browser) && Ours(poll) ? new GatewayStart(true, browser, poll, null) : new GatewayStart(false, null, null, "Paynow gave an unexpected address.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return new GatewayStart(false, null, null, "Paynow could not be reached. Try again shortly.");
        }
    }

    public async Task<GatewayStatus?> PollAsync(string pollUrl, CancellationToken ct)
    {
        if (!IsConfigured || !Ours(pollUrl)) return null;
        try
        {
            using var response = await _transport.Http.PostAsync(pollUrl, new FormUrlEncodedContent(Array.Empty<KeyValuePair<string, string>>()), ct);
            return Read(Decode(await response.Content.ReadAsStringAsync(ct)));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }

    public GatewayStatus? Read(IReadOnlyList<KeyValuePair<string, string>> fields)
    {
        if (!Signed(fields) || Value(fields, "status").Length == 0) return null;
        decimal.TryParse(Value(fields, "amount"), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount);
        return new GatewayStatus(Value(fields, "status"), Value(fields, "reference") is { Length: > 0 } r ? r : null,
            Value(fields, "paynowreference") is { Length: > 0 } p ? p : null, amount);
    }
}
