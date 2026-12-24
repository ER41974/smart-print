# Local print connector (preview)

This approved evolution extends README **Batch Printing**, **Per-Document Settings**,
and **Multi-Printer Support**, retaining WPF and .NET 8. Stability and refusal of
unverified settings take priority over silently falling back to printer defaults.

## Architecture and contract

Manual selection and external adapters use `PrintCoordinator`, one dispatch gate,
one queue, and one persistent journal. The core has no Codex dependency. The MCP
stdio adapter uses the official C# SDK and forwards version 1 `PrintRequest`
objects over a named pipe whose name includes the Windows SID. Both ends use
`CurrentUserOnly`. Run both processes under the same Windows account. This is a
local desktop service, not a remote service or a sandbox bypass.

Required request fields: UUID `requestId`, absolute local `filePath`, exact installed
`printerName`. Optional fields: `copies` (1–99), `isColor`, `quality` (Default/Draft/Normal/High),
`orientation` (Portrait/Landscape/Auto, default Portrait), `duplex` (OneSided/TwoSidedLongEdge/TwoSidedShortEdge),
`pagesPerSheet` (1/2/4/6/9/16), `version` (1). A quality the driver does not offer is refused.
`Auto` keeps the orientation of each PDF page or image.

Tools: `list_printers`, `find_files`, `preview`, `submit`, `status`, `cancel`.
`preview` validates printer settings and reports the printable area without sending
anything. Images fit entirely inside that area. The printer's current paper size
is retained and reported; check it before submission. A simplex-only driver may
omit Duplexing, but this is accepted only if Windows also reports no automatic
duplex support. Other driver substitutions are refused.

Use a new UUID only for a new intentional print. A retry of an identical request
returns its existing job. Reusing an ID with different parameters is refused.
History is flushed before dispatch. An interrupted dispatch becomes `Unknown`
after restart and is never automatically retried. Keep the journal: deleting it
removes the duplicate-protection record. Clearing the visible queue does not
erase recorded requests. Manual items become persistent when dispatch is attempted;
unsubmitted manual selections are not restored. External queued requests are stored
at submission. Serialized access to the coordinator is owned by the UI dispatcher.

## Sources and privacy

`allowed-folders.json` in the data directory is a JSON array of authorized local
directories. Defaults authorize only the installation's inbox. Search inspects at
most 10,000 entries and returns at most 100 matches; results can be partial.
UNC paths, alternate data streams, and reparse points are refused. A file selected
manually is authorized individually for the current application session, wherever it
is (network share, OneDrive); selecting it does not grant directory-wide search. The source is held against modification
while the engine reads it. The boundary trusts other processes under the same user;
it does not defend against a compromised Windows account.

A Drive URL is not a local file. Retrieve the file with the client's existing,
authorized Google Drive connection and materialize it in the inbox first. The
connector neither reads Drive credentials nor establishes a new Google connection.
Private input documents, histories, settings, and logs must never enter this public
repository. Use synthetic fixtures for tests.

## Status and cancellation

`Queued`: stored but not dispatched. `Printing`: dispatch in progress.
`Submitted`: the engine returned after sending to Windows, **not physical proof**.
`Unknown`: dispatch was interrupted or failed after data was handed to Windows.
`Error`: refused before anything was sent to Windows; Print tries these again. `Cancelled`: cancelled before dispatch.
Legacy `Completed` values remain readable but new dispatches never claim physical
completion. Spooler job ID/status are best-effort observations correlated by the
request UUID in the job name. A disappearing spooler job does not prove a page
printed. Cancellation after dispatch is explicitly refused; inspect Windows' queue.

## Office and PDF

PDF uses the existing PdfiumViewer dependency with shrink-to-margin printing.
Word, Excel and PowerPoint files (including DOC/XLS/PPT) export through installed Microsoft Office to a temporary PDF, then
use the same explicit-printer PDF path, so every setting applies to them too. Office never sends directly to a printer.
Macros are disabled, documents are opened read-only, and export errors stop the job.
Office versions and document layouts require real compatibility testing; unit
tests do not prove Office rendering. The legacy PdfiumViewer .NET Framework
compatibility warning remains. Do not present untested client or Office support as
certified.

## Installation and Codex

Build/test the solution with the .NET 8 SDK on Windows. Publish App, Mcp, and
Diagnostics into package directories `app`, `mcp`, and `diagnostics`, and include
`scripts/Install.ps1`. Run that script to install alongside existing versions.
It retains the previous version pointer and all previous version directories.
To roll back, close the new application and launch the previous version with the
same data directory, or reopen the pre-existing installation. Never retry an
uncertain print as part of rollback.

Configure a local Codex MCP server with the installed `mcp/SmartPrint.Mcp.exe`,
argument `--start-app`, and environment variable `SMARTPRINT_DATA_DIR` pointing to
the installation's `data` directory. Register it through Codex's supported MCP
configuration and permission mechanisms. The flag starts the sibling desktop app
in the connector's Windows context if the pipe is absent; it does not elevate.
Keep stdout dedicated to MCP. Allow a 90-second tool timeout for slow drivers.

A passing standalone MCP client test is not proof that Codex has loaded the
connector. Verify the actual Codex `list_printers` tool after configuration. Claude
Code, Hermès, and Gemini can use adapters to this same contract, but are not claimed
compatible until tested individually.

References: [Codex MCP](https://learn.chatgpt.com/docs/extend/mcp?surface=cli),
[official C# SDK](https://github.com/modelcontextprotocol/csharp-sdk),
[Windows job settings](https://learn.microsoft.com/en-us/dotnet/api/system.printing.printqueue.currentjobsettings),
[spooler observations](https://learn.microsoft.com/en-us/dotnet/api/system.printing.printqueue.getprintjobinfocollection).
