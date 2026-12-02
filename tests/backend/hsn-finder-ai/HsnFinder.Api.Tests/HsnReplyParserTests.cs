using HsnFinder.Api.Models.Responses;
using HsnFinder.Api.Services;

namespace HsnFinder.Api.Tests;

public sealed class HsnReplyParserTests
{
    public static TheoryData<string, string[]> PromptExamples => new()
    {
        {
            """[{"hsn_number":"85171300","gst_rate":"18%"},{"hsn_number":"85171400","gst_rate":"18%"}]""",
            ["85171300 18%", "85171400 18%"]
        },
        {
            """[{"hsn_number":"10063020","gst_rate":"5%"},{"hsn_number":"10063020","gst_rate":"0%"}]""",
            ["10063020 5%", "10063020 0%"]
        },
        {
            """[{"hsn_number":"84713010","gst_rate":"18%"}]""",
            ["84713010 18%"]
        },
        { "[]", [] },
        { " [] \n", [] }
    };

    [Theory]
    [MemberData(nameof(PromptExamples))]
    public void Parse_ReplyInThePromptExampleShape_ReturnsThePairsInOrder(string reply, string[] expected)
    {
        var result = HsnReplyParser.Parse(reply);

        Assert.Null(result.FailureReason);
        Assert.Equal(0, result.DroppedItems);
        Assert.Equal(expected, Describe(result.Suggestions));
        Assert.True(result.IsCacheable);
    }

    [Theory]
    [InlineData(null, "empty_reply")]
    [InlineData("", "empty_reply")]
    [InlineData("   ", "empty_reply")]
    [InlineData("I could not find that product.", "not_json")]
    [InlineData("""Here you go: [{"hsn_number":"10063020","gst_rate":"5%"}]""", "not_json")]
    [InlineData("""[{"hsn_number":"10063020","gst_rate":"5%"}] ([cbic-gst.gov.in](https://cbic-gst.gov.in))""", "not_json")]
    [InlineData("```json\n[{\"hsn_number\":\"10063020\",\"gst_rate\":\"5%\"}]\n```", "not_json")]
    [InlineData("""[{"hsn_number":"10063020","gst_rate":"5%"}""", "not_json")]
    [InlineData("""{"hsn_number":"10063020","gst_rate":"5%"}""", "not_an_array")]
    [InlineData("\"10063020\"", "not_an_array")]
    [InlineData("null", "not_an_array")]
    public void Parse_ReplyThatIsNotAJsonArray_ReturnsNoPairsAndAReason(string? reply, string expectedReason)
    {
        var result = HsnReplyParser.Parse(reply);

        Assert.Empty(result.Suggestions);
        Assert.Equal(expectedReason, result.FailureReason);
        Assert.False(result.IsCacheable);
    }

    [Theory]
    [InlineData("8517")]
    [InlineData("851713")]
    [InlineData("85171300")]
    public void Parse_HsnNumberOfFourSixOrEightDigits_IsKept(string hsnNumber)
    {
        var result = HsnReplyParser.Parse($$"""[{"hsn_number":"{{hsnNumber}}","gst_rate":"18%"}]""");

        Assert.Equal([$"{hsnNumber} 18%"], Describe(result.Suggestions));
    }

    [Theory]
    [InlineData("\"851\"")]
    [InlineData("\"85171\"")]
    [InlineData("\"8517130\"")]
    [InlineData("\"851713000\"")]
    [InlineData("\"8517 1300\"")]
    [InlineData("\"8517.13.00\"")]
    [InlineData("\"८५१७१३००\"")]
    [InlineData("\"\"")]
    [InlineData("85171300")]
    [InlineData("null")]
    public void Parse_HsnNumberThatIsNotFourSixOrEightDigits_DropsTheItem(string hsnNumberJson)
    {
        var result = HsnReplyParser.Parse($$"""[{"hsn_number":{{hsnNumberJson}},"gst_rate":"18%"}]""");

        Assert.Empty(result.Suggestions);
        Assert.Equal(1, result.DroppedItems);
        Assert.Null(result.FailureReason);
    }

    [Theory]
    [InlineData("0%")]
    [InlineData("5%")]
    [InlineData("18%")]
    [InlineData("0.25%")]
    public void Parse_GstRateThatIsANonNegativeNumberWithPercentSign_IsKept(string gstRate)
    {
        var result = HsnReplyParser.Parse($$"""[{"hsn_number":"85171300","gst_rate":"{{gstRate}}"}]""");

        Assert.Equal([$"85171300 {gstRate}"], Describe(result.Suggestions));
    }

    [Theory]
    [InlineData("\"18\"")]
    [InlineData("\"18 %\"")]
    [InlineData("\"-5%\"")]
    [InlineData("\"%\"")]
    [InlineData("\"nil\"")]
    [InlineData("\"18%%\"")]
    [InlineData("\".5%\"")]
    [InlineData("\"5.%\"")]
    [InlineData("\"18% (if branded)\"")]
    [InlineData("18")]
    [InlineData("null")]
    public void Parse_GstRateThatIsNotANonNegativeNumberWithPercentSign_DropsTheItem(string gstRateJson)
    {
        var result = HsnReplyParser.Parse($$"""[{"hsn_number":"85171300","gst_rate":{{gstRateJson}}}]""");

        Assert.Empty(result.Suggestions);
        Assert.Equal(1, result.DroppedItems);
    }

    [Fact]
    public void Parse_ItemMissingAField_DropsOnlyThatItemAndKeepsTheOrderOfTheRest()
    {
        const string reply = """
            [
              {"hsn_number":"96081019","gst_rate":"18%"},
              {"hsn_number":"96083011"},
              {"gst_rate":"18%"},
              "96083019",
              ["96083019","18%"],
              {"hsn_number":"96083019","gst_rate":"5%"}
            ]
            """;

        var result = HsnReplyParser.Parse(reply);

        Assert.Equal(["96081019 18%", "96083019 5%"], Describe(result.Suggestions));
        Assert.Equal(4, result.DroppedItems);
        Assert.Null(result.FailureReason);
        Assert.True(result.IsCacheable);
    }

    [Fact]
    public void Parse_EveryItemInvalid_ReturnsNoPairsAndIsNotCacheable()
    {
        var result = HsnReplyParser.Parse("""[{"hsn_number":"rice","gst_rate":"5%"}]""");

        Assert.Empty(result.Suggestions);
        Assert.Equal(1, result.DroppedItems);
        Assert.False(result.IsCacheable);
    }

    [Fact]
    public void Parse_SamePairRepeated_KeepsTheFirstOccurrenceOnly()
    {
        const string reply = """
            [
              {"hsn_number":"10063020","gst_rate":"5%"},
              {"hsn_number":"10063020","gst_rate":"0%"},
              {"hsn_number":"10063020","gst_rate":"5%"}
            ]
            """;

        var result = HsnReplyParser.Parse(reply);

        Assert.Equal(["10063020 5%", "10063020 0%"], Describe(result.Suggestions));
        Assert.Equal(0, result.DroppedItems);
    }

    [Fact]
    public void Parse_ItemWithExtraFields_KeepsOnlyTheTwoKnownFields()
    {
        var result = HsnReplyParser.Parse("""[{"hsn_number":"84713010","gst_rate":"18%","note":"portable computers"}]""");

        Assert.Equal(["84713010 18%"], Describe(result.Suggestions));
    }

    private static string[] Describe(IReadOnlyList<HsnSuggestion> suggestions)
        => suggestions.Select(suggestion => $"{suggestion.HsnNumber} {suggestion.GstRate}").ToArray();
}
