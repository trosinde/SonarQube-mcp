# Tasks

## 1. Client setup

- [ ] 1.1 `ClientKind.CopilotCli`: config path, entry, command, write, detect, CLI lookup, prompt (D2). Verify: `ClientSetupFamilyTests.Copilot_cli_*`
- [ ] 1.2 `ClientKind.OpenCode` with format 1.x/2.x: detect, write into the detected level, duplicate check, status detail (D3). Verify: `ClientSetupFamilyTests.Opencode_*`
- [ ] 1.3 OpenCode in WSL: path conversion, entry, prompt (D4). Verify: `ClientSetupFamilyTests.Wsl_*`
- [ ] 1.4 Prompt texts, targets and test question (D6, D8). Verify: `ClientPromptTests`
- [ ] 1.5 Remove for Copilot CLI and OpenCode (D7). Verify: `ClientSetupFamilyTests.Remove_*`

## 2. Page

- [ ] 2.1 `ToolCard` with CLI/Desktop toggle, `ClientsViewModel.Tools`, OpenCode Desktop side, folded prompt (D1, D5). Verify: `ClientSetupFamilyTests.Page_*`
- [ ] 2.2 `ClientsView.xaml` after the artboard, theme colours only (D10). Verify: build, screenshot `clients.png` from `screenshots.yml`
- [ ] 2.3 Overview lists all five clients (D9). Verify: `ClientSetupFamilyTests.Overview_*`, `ClientSetupTests.Handshake_names_match_their_client`

## 3. Docs

- [ ] 3.1 Manual: `manager.md`, `troubleshooting.md`, `installation.md`, README. Verify: `build/Build-Manual.ps1 -SkipPdf`
- [ ] 3.2 Re-render `clients.png`, `overview.png`, `wizard.png` and the README pictures with `screenshots.yml`. Verify: look at the pictures
- [ ] 3.3 `openspec validate --all --strict`, all tests and CI green
- [ ] 3.4 Owner, Windows: try Copilot CLI and OpenCode 2.x on a real machine
