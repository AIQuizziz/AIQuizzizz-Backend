using CleanArchitectureBase.Application.EssaySets.Media;

namespace CleanArchitectureBase.Application.UnitTests.EssaySets;

public class MediaRefsTests
{
    private static readonly Guid G1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid G2 = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Test]
    public void Extract_FindsMarkdownHtmlAndPlainRefs()
    {
        string content = $"a ![](media:{G1})\n<img src=\"media:{G2}\">\n![](MEDIA:{G1.ToString().ToUpperInvariant()})";

        IReadOnlyList<Guid> ids = MediaRefs.Extract(content);

        ids.Should().Equal(G1, G2);
    }

    [Test]
    public void Extract_IgnoresInvalidGuid()
    {
        MediaRefs.Extract("media:123 media:not-a-guid").Should().BeEmpty();
        MediaRefs.Extract(null).Should().BeEmpty();
    }

    [Test]
    public void Strip_RemovesMarkdownImage()
    {
        MediaRefs.Strip($"x ![](media:{G1}) y", G1).Should().Be("x  y");
    }

    [Test]
    public void Strip_RemovesHtmlImg()
    {
        MediaRefs.Strip($"<p>a<img src=\"media:{G1}\" alt=\"\">b</p>", G1).Should().Be("<p>ab</p>");
    }

    [Test]
    public void Strip_KeepsOtherRefs()
    {
        string result = MediaRefs.Strip($"![](media:{G1})|![](media:{G2})|media:{G1}", G1);

        result.Should().Be($"|![](media:{G2})|");
    }
}
