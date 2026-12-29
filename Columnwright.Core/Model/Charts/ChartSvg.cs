using System.Globalization;
using System.Net;
using System.Text;

namespace Columnwright;

/// <summary>A chart as SVG, to be put in an exported page.</summary>
internal static class ChartSvg
{
    public static string Build(ChartData data, int width = 800, int height = 420)
    {
        static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        static string Color(int color) => "#" + color.ToString("X6", CultureInfo.InvariantCulture);
        static string Title(ChartHit? hit) => hit == null ? string.Empty : $"<title>{WebUtility.HtmlEncode(hit.Tip)}</title>";

        var svg = new StringBuilder();
        svg.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {width} {height}\" width=\"{width}\" " +
            "style=\"max-width:100%;height:auto;break-inside:avoid\" font-family=\"Segoe UI, Arial, sans-serif\">");
        foreach (var shape in ChartLayout.Build(data, width, height))
            svg.AppendLine(shape switch
            {
                ChartRect r => $"<rect x=\"{N(r.X)}\" y=\"{N(r.Y)}\" width=\"{N(r.Width)}\" height=\"{N(r.Height)}\" fill=\"{Color(r.Color)}\">{Title(r.Hit)}</rect>",
                ChartLine l => $"<line x1=\"{N(l.X1)}\" y1=\"{N(l.Y1)}\" x2=\"{N(l.X2)}\" y2=\"{N(l.Y2)}\" stroke=\"{Color(l.Color)}\" stroke-width=\"{N(l.Thickness)}\"/>",
                ChartDot d => $"<circle cx=\"{N(d.X)}\" cy=\"{N(d.Y)}\" r=\"{N(d.Radius)}\" fill=\"{Color(d.Color)}\">{Title(d.Hit)}</circle>",
                ChartText t => $"<text x=\"{N(t.X)}\" y=\"{N(t.Y)}\" dominant-baseline=\"central\" font-size=\"{N(t.Size)}\" fill=\"{Color(t.Color)}\"" +
                    (t.Align == ChartAlign.Left ? "" : $" text-anchor=\"{(t.Align == ChartAlign.Center ? "middle" : "end")}\"") +
                    (t.Bold ? " font-weight=\"bold\"" : "") + $">{WebUtility.HtmlEncode(t.Text)}</text>",
                _ => string.Empty
            });
        return svg.Append("</svg>").ToString();
    }
}
