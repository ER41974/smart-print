# Smart Print

**Smart Print** is a Windows batch printing application built with WPF and .NET 8 LTS. It serves as a free, local alternative to commercial tools like Print Conductor.

> **OFFICIAL REFERENCE DOCUMENT**
> This README.md is an official reference document. All discussions, features, and changes must align with it.

## Key Features

*   **Batch Printing**: Drag and drop or pick multiple files (PDF, images, Word, Excel, PowerPoint) and print them at once.
*   **Per-Document Settings**: Individual control over:
    *   Number of copies
    *   Color / B&W selection
    *   Print quality
    *   Orientation (Auto, Portrait, Landscape) and duplex
    *   Pages per sheet (1, 2, 4, 6, 9, 16)
    *   Target printer
*   **UI Customization**: Adjustable UI scale (100% - 150%) for better readability.
*   **Multi-Printer Support**: Select different printers for different documents in the batch.
*   **Localization**: French (FR) and English (EN) language selection.

## Technology Stack

*   **.NET 8 LTS**: The project strictly targets the Long Term Support version of .NET for stability.
*   **WPF**: Windows Presentation Foundation for the desktop UI.
*   **GitHub Actions CI**: Automated build and verification pipeline.

## Project Status

**Status**: MVP / In Active Development

The project is currently in the MVP phase, focusing on core stability and essential features.

## Local automation preview

The local connector extends **Batch Printing**, **Per-Document Settings**, and
**Multi-Printer Support** with a shared manual/automation dispatch pipeline,
persistent request history, duplicate protection, explicit printer validation,
and a client-independent versioned request contract. Codex is the first intended
MCP entry point; other clients require their own compatibility tests.

See [local connector setup, status semantics, and limitations](docs/LOCAL_CONNECTOR.md).
An accepted or submitted request is not confirmation that paper physically printed.
