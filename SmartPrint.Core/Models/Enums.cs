namespace SmartPrint.Core.Models;

public enum PrintJobStatus
{
    Queued,
    Printing,
    Completed,
    Error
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
    // Auto keeps each page/document in its native orientation.
    Auto,
    Portrait,
    Landscape
}

public enum PrintDuplex
{
    OneSided,
    TwoSidedLongEdge,
    TwoSidedShortEdge
}
