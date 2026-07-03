using CobolDocumentor.Export;
using CobolDocumentor.Model;
using CobolDocumentor.Parsing;
using Xunit;

namespace CobolDocumentor.Tests;

public sealed class SimpleHtmlGraphExporterTests
{
    [Fact]
    public void RenderProducesStandaloneSvgHtml()
    {
        var program = new CobolProgramModel("SAMPLE", "sample.cbl")
        {
            MemoryStack = CobolMemoryStack.FromDeclarations(
            [
                "01 CUSTOMER-AREA.",
                " 05 WS-COUNT PIC 9(02).",
                " 05 WS-ALT REDEFINES WS-COUNT PIC X(02)."
            ])
        };

        var paragraph = new CobolParagraph("0000-MAIN.");
        paragraph.Statements.Add(CobolProgramLoader.ParseStatement("MOVE WS-ALT TO WS-COUNT."));
        program.Paragraphs.Add(paragraph);

        var html = SimpleHtmlGraphExporter.Render(GraphifyExporter.Export(program), "SAMPLE");

        Assert.Contains("<svg", html);
        Assert.Contains("variable:ws-alt", html);
        Assert.Contains("redefines", html);
        Assert.Contains("references", html);
    }

    [Fact]
    public void AutoModeUsesInteractiveExplorerWhenGraphIsLarge()
    {
        var graph = CreateGraph(5);
        var html = SimpleHtmlGraphExporter.Render(
            graph,
            "LARGE",
            new HtmlGraphExportOptions { Mode = HtmlGraphRenderMode.Auto, MaxFullRenderNodes = 3 });

        Assert.Contains("Interactive explorer", html);
        Assert.Contains("id=\"search\"", html);
        Assert.Contains("id=\"graph-data\"", html);
        Assert.Contains("Visible nodes", html);
    }

    [Fact]
    public void SummaryModeDoesNotRenderTheGraphCanvas()
    {
        var graph = CreateGraph(5);
        var html = SimpleHtmlGraphExporter.Render(
            graph,
            "SUMMARY",
            new HtmlGraphExportOptions { Mode = HtmlGraphRenderMode.Summary });

        Assert.Contains("Summary mode", html);
        Assert.Contains("Node types", html);
        Assert.DoesNotContain("id=\"graph\"", html);
    }

    private static GraphifyGraph CreateGraph(int nodeCount)
    {
        var graph = new GraphifyGraph();
        for (var i = 0; i < nodeCount; i++)
        {
            graph.Nodes.Add(new Dictionary<string, object?>
            {
                ["id"] = i == 0 ? "program:sample" : $"paragraph:sample-{i}",
                ["label"] = i == 0 ? "SAMPLE" : $"{i:0000}-PARAGRAPH",
                ["type"] = i == 0 ? "program" : "paragraph"
            });
        }

        for (var i = 1; i < nodeCount; i++)
        {
            graph.Edges.Add(new Dictionary<string, object?>
            {
                ["source"] = "program:sample",
                ["target"] = $"paragraph:sample-{i}",
                ["relation"] = "contains"
            });
        }

        return graph;
    }
}
