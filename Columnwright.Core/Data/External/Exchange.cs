using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace Columnwright;

/// <summary>
/// What one pull asked for and what came back, for looking into a pull that goes wrong. It is filled in as the pull
/// goes, so one that fails part of the way has what there was.
/// </summary>
internal sealed class Exchange
{
    /// <summary>The most of a body that is shown; a text box struggles with much more.</summary>
    private const int MaxShown = 200_000;

    private string? _url, _file, _status, _body, _failure;
    private readonly List<(string Name, string Value)> _sent = new(), _received = new();

    /// <summary>The sheets of the workbook that came, if one did.</summary>
    public IReadOnlyList<string> Sheets { get; set; } = Array.Empty<string>();

    public void Request(HttpRequestMessage request)
    {
        _url = request.RequestUri!.AbsoluteUri;
        _sent.Clear();
        _sent.Add(("Host", request.RequestUri.Authority));
        _sent.AddRange(request.Headers.Select(h => (h.Key, string.Join(h.Key == "User-Agent" ? " " : ", ", h.Value))));
    }

    public void File(string path) => _file = path;

    public void Response(HttpResponseMessage response)
    {
        if (response.RequestMessage is { } request) Request(request); // after any redirects
        _status = $"HTTP/{response.Version} {(int)response.StatusCode} {response.ReasonPhrase}";
        _received.Clear();
        _received.AddRange(response.Headers.Concat(response.Content.Headers)
            .SelectMany(h => h.Value.Select(value => (h.Key, value))));
    }

    public void Body(string text) => _body = text;

    public void Failed(string why) => _failure = why;

    /// <summary>
    /// The request and the response as text. Unless <paramref name="showKeys"/>, whatever may be a key is hidden, so that
    /// the text can be passed on.
    /// </summary>
    public string Describe(bool showKeys)
    {
        var text = new StringBuilder();
        if (_file != null)
        {
            text.Append("=== Request ===\nRead the file ").Append(_file).Append('\n');
        }
        else if (_url != null)
        {
            string url = showKeys ? _url : Redact(_url);
            int path = url.IndexOf('/', url.IndexOf("://", StringComparison.Ordinal) + 3);
            text.Append("=== Request ===\nGET ").Append(path < 0 ? "/" : url[path..]).Append(" HTTP/1.1\n");
            foreach (var (name, value) in _sent) text.Append(name).Append(": ").Append(value).Append('\n');
            text.Append("\n(").Append(url).Append(")\n");
        }
        else return _failure ?? "Nothing was sent.";

        text.Append("\n=== Response ===\n");
        if (_status != null)
        {
            text.Append(_status).Append('\n');
            foreach (var (name, value) in _received)
            {
                string shown = showKeys ? value
                    : name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase) ? ExternalSource.Hidden
                    : Redact(value);
                text.Append(name).Append(": ").Append(shown).Append('\n');
            }
            text.Append('\n');
        }
        if (_body != null)
        {
            // All of it is searched before it is cut, so that no part of a key is left at the cut.
            string body = showKeys ? _body : HideEchoes(_body);
            text.Append(body.Length > MaxShown
                ? body[..MaxShown] + $"\n... ({body.Length - MaxShown:N0} more characters not shown)"
                : body);
        }
        else if (_status == null) text.Append(_failure ?? "Nothing was received.");
        if (_body == null && _status != null && _failure != null) text.Append(_failure);
        return text.ToString();
    }

    private static string Redact(string value) => new ExternalSource { Source = value }.RedactedSource();

    /// <summary>A server may repeat in its answer a key it was sent.</summary>
    private string HideEchoes(string body)
    {
        if (_url != null)
            foreach (Match value in Regex.Matches(_url, @"[?&][^=&#]*=([^&#]{6,})"))
                body = body.Replace(value.Groups[1].Value, ExternalSource.Hidden);
        return body;
    }
}
