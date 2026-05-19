# CodeChingu

AI coding assistant extension for Visual Studio 2022. Supports multiple AI providers
directly inside the IDE.

## Features

- **Multi-provider AI** -- OpenAI, OpenRouter, Anthropic Claude, Google Gemini, Ollama, DeepSeek, and OpenAI-compatible endpoints
- **Chat-based code editing** -- request changes, preview diffs, apply with one click
- **Editor context** -- automatically includes active file, selection, and cursor position
- **Git diff awareness** -- sends current working-tree diff as context for targeted edits
- **Codebase context** -- scans solution structure for relevant references
- **Slash commands** -- `/commit`, `/explain`, `/fix`, `/refactor`, `/test`, `/review`
- **Session persistence** -- chat history survives IDE restarts
- **Build service** -- LLM can invoke MSBuild to validate generated code
- **Agent tools** -- extensible tool pipeline for advanced task automation

## Requirements

- Visual Studio 2022 (17.0 or later)
- .NET Framework 4.7.2

## Build

```powershell
msbuild CodeChingu.sln /p:Configuration=Release /p:Platform="Any CPU"
```

Or open `CodeChingu.sln` in Visual Studio 2022 and build with **Release** configuration.

The output VSIX is written to `CodeChingu\bin\Release\CodeChingu_v1.0.vsix`.

## Supported Providers

| Provider           | API Key Required |
|--------------------|:----------------:|
| OpenAI             | Yes              |
| OpenRouter         | Yes              |
| OpenRouter (Free)  | Yes              |
| Anthropic          | Yes              |
| Google Gemini      | Yes              |
| DeepSeek           | Yes              |
| Ollama             | No (local)       |
| OpenAI-compatible  | Optional         |

Settings are stored under `%LOCALAPPDATA%\.codechingu\settings.json`.

## License

Proprietary. All rights reserved.
