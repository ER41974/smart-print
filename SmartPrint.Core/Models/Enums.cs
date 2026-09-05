namespace SmartPrint.Core.Models;

public enum PrintJobStatus
{
    Queued,
    Printing,
    Completed,
    Error,
    Submitted,
    Unknown,
    Cancelled
}

public enum PrintQuality
{
    Default,
    Draft,
    Normal,
    High
}

public enum FileType
{
    Unknown,
    Pdf,
    Image,
    Office
}

public enum PrintOrientation
{
    Portrait,
    Landscape
}

public enum PrintDuplex
{
    OneSided,
    TwoSidedLongEdge,
    TwoSidedShortEdge
}
