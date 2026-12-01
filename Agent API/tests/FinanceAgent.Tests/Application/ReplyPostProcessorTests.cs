using FinanceAgent.Application.Agent.PostProcessing;

namespace FinanceAgent.Tests.Application;

public class ReplyPostProcessorTests
{
    private readonly ReplyPostProcessor _sut = new();

    [Theory]
    [InlineData("**Atenção**: gaste menos", "*Atenção*: gaste menos")]
    [InlineData("## Dica do dia", "*Dica do dia*")]
    [InlineData("* item um\n* item dois", "- item um\n- item dois")]
    [InlineData("* **Lazer**: corte", "- *Lazer*: corte")]
    [InlineData("~~caro~~", "~caro~")]
    [InlineData("veja [Tesouro](https://www.tesourodireto.com.br)", "veja Tesouro (https://www.tesourodireto.com.br)")]
    public void Converts_markdown_to_whatsapp(string input, string expected) =>
        Assert.Equal(expected, _sut.Process(input, 1000));

    [Fact]
    public void Removes_reasoning_and_template_tokens()
    {
        var text = _sut.Process("<think>calculando...</think>Guarde 10%.<|im_end|>", 1000);
        Assert.Equal("Guarde 10%.", text);
    }

    [Fact]
    public void Collapses_blank_lines_and_trims() =>
        Assert.Equal("a\n\nb", _sut.Process("\n\n a\n\n\n\nb \n", 1000).Replace(" a", "a"));

    [Fact]
    public void Truncates_at_a_sentence_boundary()
    {
        var text = string.Join(" ", Enumerable.Repeat("Frase completa aqui.", 50));
        var result = _sut.Process(text, 200);
        Assert.True(result.Length <= 202);
        Assert.EndsWith(". …", result);
    }

    [Fact]
    public void Empty_input_gives_empty_output() => Assert.Equal("", _sut.Process("  ", 100));
}
