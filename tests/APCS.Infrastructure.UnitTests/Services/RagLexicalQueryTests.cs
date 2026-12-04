using APCS.Infrastructure.Services;
using FluentAssertions;

namespace APCS.Infrastructure.UnitTests.Services;

[TestClass]
public sealed class RagLexicalQueryTests
{
    [TestMethod]
    public void BuildAnyTermTsQuery_JoinsTermsWithOr()
    {
        RagService.BuildAnyTermTsQuery(["Embroidered", "sweatshirt", "teacher"])
            .Should().Be("embroidered | sweatshirt | teacher");
    }

    [TestMethod]
    public void BuildAnyTermTsQuery_DropsStopWordsAndShortTerms()
    {
        RagService.BuildAnyTermTsQuery(["gift", "for", "the", "a", "mom"])
            .Should().Be("gift | mom");
    }

    [TestMethod]
    public void BuildAnyTermTsQuery_SplitsHyphenatedTermsIntoLexemes()
    {
        RagService.BuildAnyTermTsQuery(["t-shirt", "mother's"])
            .Should().Be("shirt | mother");
    }

    [TestMethod]
    public void BuildAnyTermTsQuery_StripsTsQueryOperators()
    {
        // Operators and quotes must not reach to_tsquery, or a user query could break the search.
        RagService.BuildAnyTermTsQuery(["shirt&!dress", "(hat)", "cap:*", "'quote'"])
            .Should().Be("shirt | dress | hat | cap | quote");
    }

    [TestMethod]
    public void BuildAnyTermTsQuery_KeepsVietnameseLetters()
    {
        RagService.BuildAnyTermTsQuery(["áo", "thêu"]).Should().Be("áo | thêu");
    }

    [TestMethod]
    public void BuildAnyTermTsQuery_ReturnsNullWhenNothingIsLeft()
    {
        RagService.BuildAnyTermTsQuery(["the", "&", "a"]).Should().BeNull();
    }

    [TestMethod]
    public void SplitTextIntoChunks_UsesTokenLimitInsteadOfCharacterLimit()
    {
        var content = string.Join(' ', Enumerable.Range(1, 500).Select(index => $"word{index}"));
        var tokenizer = new RagTokenizer();

        var chunks = RagService.SplitTextIntoChunks(content, tokenizer).ToArray();

        chunks.Should().HaveCountGreaterThan(1);
        chunks.Select(chunk => RagService.CountTokens(chunk, tokenizer)).Should().AllSatisfy(count => count.Should().BeLessThanOrEqualTo(400));
        chunks[0].Should().Contain("word1");
        chunks[1].Should().Contain("word");
    }

    [TestMethod]
    public void CountTokens_CountsWordsNumbersAndPunctuationConsistently()
    {
        var tokenizer = new RagTokenizer();

        RagService.CountTokens("Hello, RAG 2.0!", tokenizer)
            .Should().Be(tokenizer.CountTokens("Hello, RAG 2.0!"));
    }
}
