using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using CobolDocumentor.Model;

namespace CobolDocumentor.Export;

/// <summary>Controls the standalone HTML graph rendering mode.</summary>
public enum HtmlGraphRenderMode
{
    /// <summary>Use a full SVG for small graphs and the interactive explorer for large graphs.</summary>
    Auto,

    /// <summary>Render only the summary dashboard and searchable tables.</summary>
    Summary,

    /// <summary>Render the interactive explorer with search, filters, and neighborhood mode.</summary>
    Interactive,

    /// <summary>Render the legacy full static SVG graph.</summary>
    Full
}

/// <summary>Options used by the standalone HTML graph exporter.</summary>
public sealed class HtmlGraphExportOptions
{
    /// <summary>Rendering mode. Auto uses Full for small graphs and Interactive for large graphs.</summary>
    public HtmlGraphRenderMode Mode { get; init; } = HtmlGraphRenderMode.Auto;

    /// <summary>Maximum node count for automatic full SVG rendering.</summary>
    public int MaxFullRenderNodes { get; init; } = 800;

    /// <summary>Maximum number of nodes rendered in one interactive neighborhood view.</summary>
    public int MaxInteractiveNodes { get; init; } = 800;

    /// <summary>Optional initial node id or label to focus in interactive mode.</summary>
    public string? FocusNode { get; init; }

    /// <summary>Initial interactive neighborhood depth.</summary>
    public int NeighborhoodDepth { get; init; } = 1;
}

/// <summary>Writes a lightweight standalone HTML graph without depending on Graphify.</summary>
public static class SimpleHtmlGraphExporter
{
    /// <summary>Exports a parsed COBOL program as a standalone HTML graph.</summary>
    public static void Write(CobolProgramModel program, string outputPath, HtmlGraphExportOptions? options = null)
    {
        Write(GraphifyExporter.Export(program), outputPath, program.Name, options);
    }

    /// <summary>Exports an existing graph as a standalone HTML graph.</summary>
    public static void Write(GraphifyGraph graph, string outputPath, string title = "COBOL graph", HtmlGraphExportOptions? options = null)
    {
        var directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(outputPath, Render(graph, title, options));
    }

    /// <summary>Renders a complete standalone HTML document containing a graph dashboard.</summary>
    public static string Render(GraphifyGraph graph, string title = "COBOL graph", HtmlGraphExportOptions? options = null)
    {
        options ??= new HtmlGraphExportOptions();
        var nodes = graph.Nodes.Select((node, index) => new PositionedNode(node, index)).ToList();
        var mode = ResolveMode(options, nodes.Count);

        return mode switch
        {
            HtmlGraphRenderMode.Summary => RenderSummary(graph, nodes, title),
            HtmlGraphRenderMode.Full => RenderFullSvg(graph, nodes, title),
            _ => RenderInteractiveExplorer(graph, nodes, title, options)
        };
    }

    private static HtmlGraphRenderMode ResolveMode(HtmlGraphExportOptions options, int nodeCount)
    {
        if (options.Mode != HtmlGraphRenderMode.Auto)
        {
            return options.Mode;
        }

        return nodeCount <= Math.Max(1, options.MaxFullRenderNodes)
            ? HtmlGraphRenderMode.Full
            : HtmlGraphRenderMode.Interactive;
    }

    private static string RenderSummary(GraphifyGraph graph, IReadOnlyList<PositionedNode> nodes, string title)
    {
        var html = new StringBuilder();
        AppendDocumentStart(html, title, "summary");
        html.AppendLine("<body>");
        AppendHeader(html, title, nodes.Count, graph.Edges.Count, "Summary mode");
        html.AppendLine("<main class=\"page\">");
        AppendStats(html, graph, nodes);
        AppendTypeTable(html, nodes);
        AppendRelationTable(html, graph);
        html.AppendLine("<section class=\"panel\"><h2>Large graph guidance</h2><p>This summary intentionally avoids rendering the full graph. Use <code>--html-mode interactive</code> or <code>--html-focus &lt;node-or-label&gt;</code> to explore neighborhoods without opening a 2,000+ node hairball.</p></section>");
        AppendDataScript(html, graph, new HtmlGraphExportOptions { Mode = HtmlGraphRenderMode.Summary });
        html.AppendLine("</main></body></html>");
        return html.ToString();
    }

    private static string RenderInteractiveExplorer(GraphifyGraph graph, IReadOnlyList<PositionedNode> nodes, string title, HtmlGraphExportOptions options)
    {
        var html = new StringBuilder();
        AppendDocumentStart(html, title, "interactive");
        html.AppendLine($"<body data-focus=\"{EscapeAttribute(options.FocusNode ?? string.Empty)}\" data-depth=\"{Math.Max(0, options.NeighborhoodDepth)}\" data-max-visible=\"{Math.Max(50, options.MaxInteractiveNodes)}\">");
        AppendHeader(html, title, nodes.Count, graph.Edges.Count, "Interactive explorer");
        html.AppendLine("<main class=\"page\">");
        AppendStats(html, graph, nodes);
        html.AppendLine("<section class=\"panel\">");
        html.AppendLine("<h2>Explorer</h2>");
        html.AppendLine("<div class=\"toolbar\"><label>Search / focus <input id=\"search\" type=\"search\" placeholder=\"node id, label, variable, paragraph...\"></label><label>Depth <input id=\"depth\" type=\"number\" min=\"0\" max=\"6\" value=\"1\"></label><button id=\"reset\" type=\"button\">Reset</button></div>");
        html.AppendLine("<div id=\"filters\" class=\"filters\"></div>");
        html.AppendLine("<p id=\"status\" class=\"status\"></p>");
        html.AppendLine("<svg id=\"graph\" viewBox=\"0 0 1200 720\" role=\"img\" aria-label=\"Filtered COBOL dependency graph\"></svg>");
        html.AppendLine("</section>");
        html.AppendLine("<section class=\"grid two\"><div class=\"panel\"><h2>Visible nodes</h2><div id=\"node-table\"></div></div><div class=\"panel\"><h2>Visible edges</h2><div id=\"edge-table\"></div></div></section>");
        AppendTypeTable(html, nodes);
        AppendRelationTable(html, graph);
        AppendDataScript(html, graph, options);
        AppendExplorerScript(html);
        html.AppendLine("</main></body></html>");
        return html.ToString();
    }

    private static string RenderFullSvg(GraphifyGraph graph, IReadOnlyList<PositionedNode> nodes, string title)
    {
        var byId = nodes.ToDictionary(node => node.Id, StringComparer.OrdinalIgnoreCase);
        PositionNodes(nodes);

        var html = new StringBuilder();
        AppendDocumentStart(html, title, "full");
        html.AppendLine("<body>");
        AppendHeader(html, title, nodes.Count, graph.Edges.Count, "Full SVG mode");
        html.AppendLine("<svg class=\"full-graph\" viewBox=\"0 0 1200 800\" role=\"img\" aria-label=\"COBOL dependency graph\">");

        foreach (var edge in graph.Edges)
        {
            var source = Value(edge, "source");
            var target = Value(edge, "target");
            if (!byId.TryGetValue(source, out var sourceNode) || !byId.TryGetValue(target, out var targetNode))
            {
                continue;
            }

            var relation = Value(edge, "relation");
            html.AppendLine($"<line class=\"edge\" x1=\"{N(sourceNode.X)}\" y1=\"{N(sourceNode.Y)}\" x2=\"{N(targetNode.X)}\" y2=\"{N(targetNode.Y)}\"><title>{Escape(relation)}</title></line>");
            html.AppendLine($"<text class=\"edge-label\" x=\"{N((sourceNode.X + targetNode.X) / 2)}\" y=\"{N((sourceNode.Y + targetNode.Y) / 2)}\">{Escape(relation)}</text>");
        }

        foreach (var node in nodes)
        {
            html.AppendLine($"<circle class=\"node {EscapeCss(node.Type)}\" cx=\"{N(node.X)}\" cy=\"{N(node.Y)}\" r=\"18\"><title>{Escape(node.Id)}</title></circle>");
            html.AppendLine($"<text class=\"node-label\" x=\"{N(node.X + 24)}\" y=\"{N(node.Y + 4)}\">{Escape(node.Label)}</text>");
        }

        html.AppendLine("</svg></body></html>");
        return html.ToString();
    }

    private static void AppendDocumentStart(StringBuilder html, string title, string mode)
    {
        html.AppendLine("<!doctype html>");
        html.AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        html.AppendLine($"<title>{Escape(title)}</title>");
        html.AppendLine($"<meta name=\"cobol-documentor-html-mode\" content=\"{EscapeAttribute(mode)}\">");
        html.AppendLine("""
<style>
:root{color-scheme:dark;--bg:#0f172a;--panel:#111827;--panel2:#020617;--muted:#94a3b8;--text:#e5e7eb;--border:#334155;--accent:#38bdf8}*{box-sizing:border-box}body{margin:0;font-family:Segoe UI,Arial,sans-serif;background:var(--bg);color:var(--text)}header{position:sticky;top:0;z-index:4;padding:14px 18px;background:var(--panel2);border-bottom:1px solid var(--border)}header strong{font-size:18px}.page{padding:16px;display:grid;gap:16px}.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(160px,1fr));gap:12px}.card,.panel{background:var(--panel);border:1px solid var(--border);border-radius:10px;padding:12px}.card .value{font-size:24px;font-weight:700}.card .label,.status{color:var(--muted)}.grid.two{display:grid;grid-template-columns:1fr 1fr;gap:16px}.toolbar,.filters{display:flex;gap:12px;align-items:center;flex-wrap:wrap;margin:8px 0 12px}.toolbar input{background:#020617;color:var(--text);border:1px solid var(--border);border-radius:6px;padding:6px 8px}.toolbar input[type=search]{min-width:360px}.toolbar button{background:#1e293b;color:var(--text);border:1px solid var(--border);border-radius:6px;padding:7px 12px;cursor:pointer}.filters label{border:1px solid var(--border);border-radius:999px;padding:5px 9px;background:#020617}svg{display:block;width:100%;height:72vh;min-height:520px;background:#0b1120;border:1px solid var(--border);border-radius:8px}.full-graph{width:100vw;height:calc(100vh - 54px);border:0;border-radius:0}.edge{stroke:#64748b;stroke-width:1.2}.edge-label{fill:#94a3b8;font-size:10px}.node-label{fill:#e5e7eb;font-size:11px}.node{stroke:#bfdbfe;stroke-width:1.5;cursor:pointer}.program{fill:#7c3aed}.paragraph{fill:#0891b2}.variable{fill:#16a34a}.statement{fill:#ea580c}.copy{fill:#be123c}.file{fill:#ca8a04}.unknown{fill:#2563eb}table{width:100%;border-collapse:collapse;font-size:13px}th,td{border-bottom:1px solid var(--border);padding:6px;text-align:left;vertical-align:top}th{color:#cbd5e1;background:#020617;position:sticky;top:0}.table-wrap{max-height:420px;overflow:auto}.pill{display:inline-block;border:1px solid var(--border);border-radius:999px;padding:1px 6px;color:#cbd5e1;background:#020617}code{background:#020617;border:1px solid var(--border);padding:1px 4px;border-radius:4px}@media(max-width:900px){.grid.two{grid-template-columns:1fr}.toolbar input[type=search]{min-width:220px}}
</style>
""");
        html.AppendLine("</head>");
    }

    private static void AppendHeader(StringBuilder html, string title, int nodeCount, int edgeCount, string mode)
    {
        html.AppendLine($"<header><strong>{Escape(title)}</strong> — {nodeCount} nodes, {edgeCount} edges <span class=\"pill\">{Escape(mode)}</span></header>");
    }

    private static void AppendStats(StringBuilder html, GraphifyGraph graph, IReadOnlyList<PositionedNode> nodes)
    {
        html.AppendLine("<section class=\"cards\">");
        html.AppendLine(Card("Nodes", nodes.Count));
        html.AppendLine(Card("Edges", graph.Edges.Count));
        html.AppendLine(Card("Node types", nodes.Select(node => node.Type).Distinct(StringComparer.OrdinalIgnoreCase).Count()));
        html.AppendLine(Card("Relations", graph.Edges.Select(edge => Value(edge, "relation")).Distinct(StringComparer.OrdinalIgnoreCase).Count()));
        html.AppendLine("</section>");
    }

    private static string Card(string label, int value) => $"<div class=\"card\"><div class=\"value\">{value.ToString("N0", CultureInfo.InvariantCulture)}</div><div class=\"label\">{Escape(label)}</div></div>";

    private static void AppendTypeTable(StringBuilder html, IReadOnlyList<PositionedNode> nodes)
    {
        html.AppendLine("<section class=\"panel\"><h2>Node types</h2><div class=\"table-wrap\"><table><thead><tr><th>Type</th><th>Count</th></tr></thead><tbody>");
        foreach (var group in nodes.GroupBy(node => string.IsNullOrWhiteSpace(node.Type) ? "unknown" : node.Type, StringComparer.OrdinalIgnoreCase).OrderByDescending(group => group.Count()))
        {
            html.AppendLine($"<tr><td>{Escape(group.Key)}</td><td>{group.Count()}</td></tr>");
        }

        html.AppendLine("</tbody></table></div></section>");
    }

    private static void AppendRelationTable(StringBuilder html, GraphifyGraph graph)
    {
        html.AppendLine("<section class=\"panel\"><h2>Edge relations</h2><div class=\"table-wrap\"><table><thead><tr><th>Relation</th><th>Count</th></tr></thead><tbody>");
        foreach (var group in graph.Edges.GroupBy(edge => Value(edge, "relation"), StringComparer.OrdinalIgnoreCase).OrderByDescending(group => group.Count()))
        {
            html.AppendLine($"<tr><td>{Escape(group.Key)}</td><td>{group.Count()}</td></tr>");
        }

        html.AppendLine("</tbody></table></div></section>");
    }

    private static void AppendDataScript(StringBuilder html, GraphifyGraph graph, HtmlGraphExportOptions options)
    {
        var payload = new
        {
            graph.Nodes,
            graph.Edges,
            options = new
            {
                focus = options.FocusNode ?? string.Empty,
                depth = Math.Max(0, options.NeighborhoodDepth),
                maxVisible = Math.Max(50, options.MaxInteractiveNodes)
            }
        };
        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { Encoder = JavaScriptEncoder.Default });
        html.AppendLine($"<script id=\"graph-data\" type=\"application/json\">{json}</script>");
    }

    private static void AppendExplorerScript(StringBuilder html)
    {
        html.AppendLine("""
<script>
const payload = JSON.parse(document.getElementById('graph-data').textContent);
const nodes = payload.Nodes || payload.nodes || [];
const edges = payload.Edges || payload.edges || [];
const options = payload.options || {};
const nodesById = new Map(nodes.map(n => [String(n.id || ''), n]));
const adjacency = new Map();
for (const node of nodes) adjacency.set(String(node.id || ''), []);
for (const edge of edges) {
  const source = String(edge.source || '');
  const target = String(edge.target || '');
  if (!adjacency.has(source)) adjacency.set(source, []);
  if (!adjacency.has(target)) adjacency.set(target, []);
  adjacency.get(source).push({id: target, edge, direction: 'out'});
  adjacency.get(target).push({id: source, edge, direction: 'in'});
}
const search = document.getElementById('search');
const depthInput = document.getElementById('depth');
const status = document.getElementById('status');
const svg = document.getElementById('graph');
const filters = document.getElementById('filters');
const maxVisible = Number(options.maxVisible || document.body.dataset.maxVisible || 800);
depthInput.value = String(options.depth ?? document.body.dataset.depth ?? 1);
search.value = options.focus || document.body.dataset.focus || '';
const types = [...new Set(nodes.map(n => String(n.type || 'unknown')))].sort((a,b) => a.localeCompare(b));
for (const type of types) {
  const label = document.createElement('label');
  const checked = type !== 'statement';
  label.innerHTML = `<input type="checkbox" data-type="${escapeHtml(type)}" ${checked ? 'checked' : ''}> ${escapeHtml(type)}`;
  filters.appendChild(label);
}
function selectedTypes(){return new Set([...filters.querySelectorAll('input[data-type]:checked')].map(input => input.dataset.type));}
function escapeHtml(value){return String(value ?? '').replace(/[&<>"']/g, ch => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[ch]));}
function cssClass(value){return String(value || 'unknown').toLowerCase().replace(/[^a-z0-9_-]+/g,'-') || 'unknown';}
function findNode(query){
  const q = String(query || '').trim().toLowerCase();
  if (!q) return nodes.find(n => String(n.type || '').toLowerCase() === 'program') || nodes[0] || null;
  return nodesById.get(query) || nodes.find(n => String(n.id || '').toLowerCase() === q) || nodes.find(n => String(n.label || '').toLowerCase() === q) || nodes.find(n => String(n.id || '').toLowerCase().includes(q) || String(n.label || '').toLowerCase().includes(q));
}
function neighborhood(seedId, depth){
  if (!seedId || !nodesById.has(seedId)) return new Set();
  const seen = new Set([seedId]);
  let frontier = [seedId];
  for (let d = 0; d < depth; d++) {
    const next = [];
    for (const id of frontier) {
      for (const item of adjacency.get(id) || []) {
        if (!seen.has(item.id)) { seen.add(item.id); next.push(item.id); }
      }
    }
    frontier = next;
  }
  return seen;
}
function priority(node){
  const type = String(node.type || 'unknown');
  return type === 'program' ? 0 : type === 'paragraph' ? 1 : type === 'copy' ? 2 : type === 'file' ? 3 : type === 'variable' ? 4 : type === 'statement' ? 8 : 6;
}
function render(){
  const query = search.value.trim();
  const depth = Math.max(0, Number(depthInput.value || 0));
  const allowed = selectedTypes();
  const focus = findNode(query);
  let visibleIds = neighborhood(focus && String(focus.id), depth);
  if (visibleIds.size === 0) visibleIds = new Set(nodes.sort((a,b) => priority(a)-priority(b)).slice(0, maxVisible).map(n => String(n.id || '')));
  let visibleNodes = [...visibleIds].map(id => nodesById.get(id)).filter(Boolean).filter(n => allowed.has(String(n.type || 'unknown')));
  visibleNodes.sort((a,b) => priority(a)-priority(b) || String(a.label || '').localeCompare(String(b.label || '')));
  let truncated = false;
  if (visibleNodes.length > maxVisible) { visibleNodes = visibleNodes.slice(0, maxVisible); truncated = true; }
  const visibleSet = new Set(visibleNodes.map(n => String(n.id || '')));
  const visibleEdges = edges.filter(e => visibleSet.has(String(e.source || '')) && visibleSet.has(String(e.target || '')));
  status.textContent = `${visibleNodes.length} visible node(s), ${visibleEdges.length} visible edge(s)` + (focus ? ` — focus: ${focus.label || focus.id}` : '') + (truncated ? ` — truncated at ${maxVisible}` : '');
  renderSvg(visibleNodes, visibleEdges);
  renderNodeTable(visibleNodes);
  renderEdgeTable(visibleEdges);
}
function renderSvg(visibleNodes, visibleEdges){
  svg.textContent = '';
  const cx = 600, cy = 360;
  const byId = new Map(visibleNodes.map((node, index) => {
    const angle = Math.PI * 2 * index / Math.max(1, visibleNodes.length);
    const radius = visibleNodes.length < 10 ? 160 : visibleNodes.length < 80 ? 260 : 310;
    return [String(node.id || ''), {node, x: cx + Math.cos(angle)*radius, y: cy + Math.sin(angle)*radius}];
  }));
  for (const edge of visibleEdges) {
    const s = byId.get(String(edge.source || '')); const t = byId.get(String(edge.target || ''));
    if (!s || !t) continue;
    const line = document.createElementNS('http://www.w3.org/2000/svg','line');
    line.setAttribute('class','edge'); line.setAttribute('x1',s.x); line.setAttribute('y1',s.y); line.setAttribute('x2',t.x); line.setAttribute('y2',t.y);
    line.appendChild(svgTitle(edge.relation || ''));
    svg.appendChild(line);
  }
  for (const item of byId.values()) {
    const circle = document.createElementNS('http://www.w3.org/2000/svg','circle');
    circle.setAttribute('class',`node ${cssClass(item.node.type)}`); circle.setAttribute('cx',item.x); circle.setAttribute('cy',item.y); circle.setAttribute('r','16');
    circle.appendChild(svgTitle(item.node.id || ''));
    circle.addEventListener('click', () => { search.value = item.node.id || item.node.label || ''; render(); });
    svg.appendChild(circle);
    const label = document.createElementNS('http://www.w3.org/2000/svg','text');
    label.setAttribute('class','node-label'); label.setAttribute('x',item.x + 21); label.setAttribute('y',item.y + 4); label.textContent = item.node.label || item.node.id || '';
    svg.appendChild(label);
  }
}
function svgTitle(text){const title = document.createElementNS('http://www.w3.org/2000/svg','title'); title.textContent = String(text || ''); return title;}
function renderNodeTable(visibleNodes){
  document.getElementById('node-table').innerHTML = table(['Type','Label','Id'], visibleNodes.slice(0,250).map(n => [pill(n.type), escapeHtml(n.label || ''), escapeHtml(n.id || '')]));
}
function renderEdgeTable(visibleEdges){
  document.getElementById('edge-table').innerHTML = table(['Relation','Source','Target'], visibleEdges.slice(0,250).map(e => [pill(e.relation), escapeHtml(e.source || ''), escapeHtml(e.target || '')]));
}
function pill(value){return `<span class="pill">${escapeHtml(value || 'unknown')}</span>`;}
function table(headers, rows){return `<div class="table-wrap"><table><thead><tr>${headers.map(h=>`<th>${escapeHtml(h)}</th>`).join('')}</tr></thead><tbody>${rows.map(row=>`<tr>${row.map(cell=>`<td>${cell}</td>`).join('')}</tr>`).join('')}</tbody></table></div>`;}
search.addEventListener('input', render);
depthInput.addEventListener('input', render);
filters.addEventListener('change', render);
document.getElementById('reset').addEventListener('click', () => { search.value=''; depthInput.value=String(options.depth ?? 1); render(); });
render();
</script>
""");
    }

    private static void PositionNodes(IReadOnlyList<PositionedNode> nodes)
    {
        const double centerX = 600;
        const double centerY = 390;
        const double radius = 310;
        var count = Math.Max(1, nodes.Count);
        for (var i = 0; i < nodes.Count; i++)
        {
            var angle = Math.PI * 2 * i / count;
            nodes[i].X = centerX + Math.Cos(angle) * radius;
            nodes[i].Y = centerY + Math.Sin(angle) * radius;
        }
    }

    private static string Value(IReadOnlyDictionary<string, object?> map, string key)
    {
        return map.TryGetValue(key, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty : string.Empty;
    }

    private static string Escape(string value) => WebUtility.HtmlEncode(value);

    private static string EscapeAttribute(string value) => WebUtility.HtmlEncode(value);

    private static string EscapeCss(string value) => string.IsNullOrWhiteSpace(value) ? "unknown" : Escape(value.ToLowerInvariant());

    private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private sealed class PositionedNode
    {
        public PositionedNode(IReadOnlyDictionary<string, object?> source, int index)
        {
            Id = Value(source, "id");
            Label = Value(source, "label");
            Type = Value(source, "type");
            Index = index;
        }

        public string Id { get; }

        public string Label { get; }

        public string Type { get; }

        public int Index { get; }

        public double X { get; set; }

        public double Y { get; set; }
    }
}
