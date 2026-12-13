using Microsoft.Extensions.DependencyInjection;
using Office.PDF.Testing.Abstractions;
using Regira.Office.PDF.Abstractions;
using Regira.Office.PDF.Models;
using Regira.Office.PDF.SelectPdf;

namespace Office.PDF.Testing;

/// <summary>
/// PDF.SelectPdf runs every shared scenario in <see cref="HtmlToPdfTestsBase"/>; below is what its
/// <see cref="SelectPdfConfig"/> decides, on the converter and on the header and footer, which carry settings of their
/// own.
/// </summary>
/// <remarks>
/// SelectPdf does not hand back the sections added to a header or footer, so their settings are read from the section
/// <see cref="PdfManager"/> builds for them, and a rendered PDF shows that they took effect.
/// </remarks>
[TestFixture]
public class SelectPdfTests() : HtmlToPdfTestsBase(new PdfManager(), "SelectPdf")
{
    [Test]
    public void Config_Defaults_Treat_The_Html_As_Untrusted()
    {
        var config = new SelectPdfConfig();

        Assert.Multiple(() =>
        {
            Assert.That(config.EnableJavaScript, Is.False);
            Assert.That(config.AllowLocalFileAccess, Is.False);
            Assert.That(config.MaxPageLoadTime, Is.EqualTo(TimeSpan.FromSeconds(15)));
        });
    }

    [Test]
    public void Default_Manager_Runs_No_Scripts_Plugins_Or_Local_Files()
    {
        var manager = new PdfManager();

        AssertSettings(manager, scripts: false, localFiles: false, seconds: 15);
    }

    [Test]
    public void Config_Reaches_The_Converter_And_Its_Sections_And_Plugins_Stay_Off()
    {
        var manager = new PdfManager(new SelectPdfConfig
        {
            EnableJavaScript = true,
            AllowLocalFileAccess = true,
            MaxPageLoadTime = TimeSpan.FromSeconds(40)
        });

        AssertSettings(manager, scripts: true, localFiles: true, seconds: 40);
    }

    [TestCase(0.2, 1)]
    [TestCase(1.2, 2)]
    [TestCase(0, 1)]
    public void Max_Page_Load_Time_Rounds_Up_To_Whole_Seconds(double seconds, int expected)
    {
        var manager = new PdfManager(new SelectPdfConfig { MaxPageLoadTime = TimeSpan.FromSeconds(seconds) });

        Assert.Multiple(() =>
        {
            Assert.That(manager.CreateConverter(new HtmlInput()).Options.MaxPageLoadTime, Is.EqualTo(expected));
            Assert.That(manager.CreateSection("<p>Band</p>").MaxPageLoadTime, Is.EqualTo(expected));
        });
    }

    [Test]
    public void A_Null_Config_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => _ = new PdfManager(null!));
    }

    // each part writes its own word over the word it starts with
    [TestCase(false)]
    [TestCase(true)]
    public async Task Scripts_Run_In_Page_Header_And_Footer_Only_When_Enabled(bool enabled)
    {
        var manager = new PdfManager(new SelectPdfConfig { EnableJavaScript = enabled });
        var input = new HtmlInput
        {
            HtmlContent = Scripted("BodyStatic", "BodyScript"),
            HeaderHtmlContent = Scripted("HeaderStatic", "HeaderScript"),
            HeaderHeight = 12,
            FooterHtmlContent = Scripted("FooterStatic", "FooterScript"),
            FooterHeight = 12
        };

        var text = (await Create(manager, input, enabled ? "_enabled" : "_disabled")).Pages[0].Text;

        var (shown, hidden) = enabled ? ("Script", "Static") : ("Static", "Script");
        foreach (var part in new[] { "Body", "Header", "Footer" })
        {
            Assert.That(text, Does.Contain(part + shown).And.Not.Contain(part + hidden), part);
        }
    }

    // each part shows a frame onto a file of its own
    [TestCase(false)]
    [TestCase(true)]
    public async Task Local_Files_Load_In_Page_Header_And_Footer_Only_When_Allowed(bool allowed)
    {
        var folder = Directory.CreateTempSubdirectory("selectpdf-local-");
        try
        {
            string Frame(string word)
            {
                var path = Path.Combine(folder.FullName, $"{word}.html");
                File.WriteAllText(path, $"<body style=\"margin:0\"><span style=\"font-size:12px;line-height:1\">{word}</span></body>");
                return $"<style>body{{margin:0}}</style><iframe src=\"{new Uri(path).AbsoluteUri}\" style=\"border:0;width:300px;height:30px\"></iframe>";
            }
            var manager = new PdfManager(new SelectPdfConfig { AllowLocalFileAccess = allowed });
            var input = new HtmlInput
            {
                HtmlContent = Frame("BodyFile"),
                HeaderHtmlContent = Frame("HeaderFile"),
                HeaderHeight = 12,
                FooterHtmlContent = Frame("FooterFile"),
                FooterHeight = 12
            };

            var text = (await Create(manager, input, allowed ? "_allowed" : "_denied")).Pages[0].Text;

            foreach (var part in new[] { "Body", "Header", "Footer" })
            {
                Assert.That(text, allowed ? Does.Contain(part + "File") : Does.Not.Contain(part + "File"), part);
            }
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Test]
    public void Without_A_Registered_Config_Dependency_Injection_Uses_The_Defaults()
    {
        using var provider = new ServiceCollection()
            .AddTransient<IHtmlToPdfService, PdfManager>()
            .BuildServiceProvider();

        var manager = (PdfManager)provider.GetRequiredService<IHtmlToPdfService>();

        AssertSettings(manager, scripts: false, localFiles: false, seconds: 15);
    }

    [Test]
    public void A_Registered_Config_Reaches_The_Manager_Through_Dependency_Injection()
    {
        using var provider = new ServiceCollection()
            .AddSingleton(new SelectPdfConfig { EnableJavaScript = true, MaxPageLoadTime = TimeSpan.FromSeconds(30) })
            .AddTransient<IHtmlToPdfService, PdfManager>()
            .BuildServiceProvider();

        var manager = (PdfManager)provider.GetRequiredService<IHtmlToPdfService>();

        AssertSettings(manager, scripts: true, localFiles: false, seconds: 30);
    }


    private static string Scripted(string initial, string scripted)
        => $"<style>body{{margin:0}}</style><span id=\"word\" style=\"font-size:12px;line-height:1\">{initial}</span>"
            + $"<script>document.getElementById('word').textContent = '{scripted}';</script>";

    private async Task<PdfFacts> Create(PdfManager manager, HtmlInput input, string suffix)
    {
        using var file = await manager.Create(input);
        return await ReadPdf(file, suffix);
    }

    // the converter's own options, and a header or footer section as the converter gets it
    private static void AssertSettings(PdfManager manager, bool scripts, bool localFiles, int seconds)
    {
        var options = manager.CreateConverter(new HtmlInput()).Options;
        var section = manager.CreateSection("<p>Band</p>");
        Assert.Multiple(() =>
        {
            Assert.That(options.JavaScriptEnabled, Is.EqualTo(scripts), "converter scripts");
            Assert.That(options.PluginsEnabled, Is.False, "converter plugins");
            Assert.That(options.DenyLocalFileAccess, Is.EqualTo(!localFiles), "converter local files");
            Assert.That(options.MaxPageLoadTime, Is.EqualTo(seconds), "converter load time");
            Assert.That(section.JavaScriptEnabled, Is.EqualTo(scripts), "section scripts");
            Assert.That(section.PluginsEnabled, Is.False, "section plugins");
            Assert.That(section.DenyLocalFileAccess, Is.EqualTo(!localFiles), "section local files");
            Assert.That(section.MaxPageLoadTime, Is.EqualTo(seconds), "section load time");
        });
    }
}
