namespace APCS.Application.Abstractions.Rag;

public interface IRagTokenizer
{
    string ModelName { get; }

    int CountTokens(string text);
}
