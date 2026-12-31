using sk0ya.Loomo.App.Services;
using Xunit;

namespace sk0ya.Loomo.Tests;

public class WebPageCanvasTests
{
    [Theory]
    [InlineData("https://example.com/", true)]
    [InlineData("http://localhost:5173/", true)]
    [InlineData("file:///C:/notes/a.html", true)]
    [InlineData("https://file.loomo/C:/notes/a.html", true)]
    [InlineData("https://0123abcd.page.loomo/index.html", true)]
    [InlineData("https://page.loomo/preview.html", false)]
    [InlineData("https://preview.loomo/a.html", false)]
    [InlineData("https://todo.viewer.loomo/index.html", false)]
    [InlineData("about:blank", false)]
    [InlineData("", false)]
    public void 外から来たページの地だけを白にする(string source, bool white)
        => Assert.Equal(white ? System.Drawing.Color.White : WebPageCanvas.Dark, WebPageCanvas.For(source));
}
