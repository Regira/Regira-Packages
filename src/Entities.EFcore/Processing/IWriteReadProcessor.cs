namespace Regira.Entities.EFcore.Processing;

/// <summary>
/// A processor that also runs on the rows a write reads, because the write needs what it fills in: the key and the content
/// of a stored attachment. It changes no stored column. Every other processor runs for an answer only.
/// </summary>
internal interface IWriteReadProcessor;
