using APCS.Application.Abstractions.Rag;
using Microsoft.ML.Tokenizers;

namespace APCS.Infrastructure.Services;

public sealed class RagTokenizer : IRagTokenizer
{
    private const string TokenizerModel = "gpt-4o";
    private readonly Tokenizer tokenizer = TiktokenTokenizer.CreateForModel(TokenizerModel);

    public string ModelName => TokenizerModel;

    public int CountTokens(string text) => Math.Max(1, tokenizer.CountTokens(text));
}
