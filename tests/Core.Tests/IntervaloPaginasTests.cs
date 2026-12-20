using MultitarefaPdf.Core;

namespace MultitarefaPdf.Core.Tests;

public class IntervaloPaginasTests
{
    [Theory]
    [InlineData("5", new[] { 5 })]
    [InlineData("1-3", new[] { 1, 2, 3 })]
    [InlineData("1-3, 5, 8-", new[] { 1, 2, 3, 5, 8, 9, 10 })]
    [InlineData("-2", new[] { 1, 2 })]
    [InlineData("5-3", new[] { 5, 4, 3 })]
    [InlineData("2;2", new[] { 2, 2 })]
    [InlineData(" 10 ", new[] { 10 })]
    [InlineData("1–3", new[] { 1, 2, 3 })]
    [InlineData("8—", new[] { 8, 9, 10 })]
    public void Interpreta_textos_validos(string texto, int[] esperado)
    {
        Assert.Equal(esperado, IntervaloPaginas.Interpretar(texto, 10));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("11")]
    [InlineData("1-2-3")]
    [InlineData("-")]
    [InlineData("1.5")]
    [InlineData("+3")]
    public void Recusa_textos_invalidos(string texto)
    {
        Assert.Throws<FormatException>(() => IntervaloPaginas.Interpretar(texto, 10));
    }

    [Fact]
    public void Numero_grande_demais_e_tratado_como_pagina_inexistente()
    {
        var erro = Assert.Throws<FormatException>(() => IntervaloPaginas.Interpretar("99999999999", 10));
        Assert.Contains("não existe", erro.Message);
    }
}
