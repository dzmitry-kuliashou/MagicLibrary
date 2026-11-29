namespace MagicLibrary.Contract.Responses;

public sealed record BookResponse(
    Guid Id,
    string FileName,
    string Title,
    string Author,
    string IndexingStatus);
