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
    // Values are explicit: the print journal stores them as numbers and older
    // journals predate Auto.
    Portrait = 0,
    Landscape = 1,
    // Keeps each page/document in its native orientation.
    Auto = 2
}

public enum PrintDuplex
{
    OneSided,
    TwoSidedLongEdge,
    TwoSidedShortEdge
}
