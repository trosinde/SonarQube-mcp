# UI proposal → WPF views

Source: design canvas of the MCP family, artboard “Connect MCP clients” of the AzDO MCP Manager
(`docs/ui-proposal/ClientsTools.dc.html` in trosinde/AzDO-mcp, also https://claude.ai/artifact/BD5muYNthi2RCYJVHckm5G),
with the product name, navigation, server name, program path and test questions of this server. Person and host names are
placeholders. The other pages have no artboard; the pictures in the manual and README are real screenshots
(`tools/Screenshots`), not renderings of this artboard.

| Artboard | Content | WPF view | View model (Manager.Core) |
|---|---|---|---|
| `ClientsTools.dc.html` | 1 · Connect MCP clients, tool cards (change `unify-client-setup`) | `src/SonarMcp.Manager/Views/ClientsView.xaml` | `ClientsViewModel` (`ToolCard`, `ClientCard`) |

`canvas.json` places the artboard on the canvas. Colours, pills and traffic lights: `Themes/Theme.xaml` with
`Colors.Light.xaml` and `Colors.Dark.xaml`.

## Deliberate deviations from the design

As in the AzDO MCP Manager, the texts of the application are authoritative:

- **Tool cards**: no vendor line (“Anthropic”, “GitHub”, “open source”) next to the tool name.
- **Copilot CLI**: when `copilot` is not on PATH the status stays “set up” or “not set up”; only the hint names the missing CLI.
- **OpenCode Desktop**: status “uses OpenCode config” and the action “Copy config path”.
- **Dark theme**: the artboard shows the light theme; the view uses theme colours only, so it also works in dark mode.
