using Net.Codecrete.QrCodeGenerator;

namespace DIYLibrary.Web.Services;

/// <summary>
/// QR code for the project repository, drawn in-process so the Pi kiosk does not call a QR web service.
/// To point it at a different address, change <see cref="Url"/> and restart the app.
/// The SVG is rebuilt from that string; there is no image file to replace.
/// </summary>
public static class RepoQr
{
    public const string Url = "https://github.com/KabLabMakerSpace/DIYLibrary";

    /// <summary>Quiet zone in modules. Four is the minimum a scanner expects.</summary>
    public const int QuietZoneModules = 4;

    private static readonly Lazy<string> Cached = new(() => Create(Url));

    public static string Markup => Cached.Value;

    public static string Create(string url)
    {
        var qr = QrCode.EncodeText(url, QrCode.Ecc.Quartile);
        var svg = qr.ToSvgString(QuietZoneModules, "#000000", "#FFFFFF");
        var start = svg.IndexOf("<svg", StringComparison.Ordinal);
        return start <= 0 ? svg : svg[start..];
    }
}
