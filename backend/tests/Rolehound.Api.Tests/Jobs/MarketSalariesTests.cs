using Rolehound.Api.Features.Jobs.Market;

namespace Rolehound.Api.Tests.Jobs;

public sealed class MarketSalariesTests
{
    [Theory]
    [InlineData("Desenvolvedor Backend C# Pleno", "Analista de Desenvolvimento de Sistemas")]
    [InlineData("Tech Lead - Data Engineer (AWS, GCP, Azure)", "Analista de Desenvolvimento de Sistemas")]
    [InlineData("Lead de Segurança da Informação | Alphaville - SP", "Gerente de Seguranca de Tecnologia da Informacao")]
    [InlineData("Analista de Segurança da Informação Pleno", "Administrador em Segurança da Informação")]
    [InlineData("Analista de QA", "Analista De Testes De Tecnologia Da Informação")]
    [InlineData("Engenheira Química de Processos", "Engenheiro Quimico")]
    [InlineData("Contador Sênior", "Contador")]
    [InlineData("Consultor de Vendas - Zona Sul - SP", "Vendedor de Comercio Varejista")]
    public void Matches_a_title_to_the_closest_occupation(string title, string occupation) =>
        Assert.Equal(occupation, MarketSalaries.Find(title, "São Paulo, SP, BR")?.Occupation);

    [Theory]
    [InlineData("Programa de Estágio 2027")]
    [InlineData("Jovem Aprendiz - Administrativo")]
    [InlineData("Vaga misteriosa sem cargo")]
    public void Gives_no_market_pay_when_no_occupation_fits(string title) => Assert.Null(MarketSalaries.Find(title, "São Paulo, SP, BR"));

    [Theory]
    [InlineData("Barueri, SP, BR", "SP")]
    [InlineData("São Paulo, São Paulo", "SP")]
    [InlineData("Porto Alegre, RS, Brasil", "RS")]
    [InlineData("BR", null)]
    [InlineData("Remoto", null)]
    [InlineData("", null)]
    public void Reads_the_state_from_the_location(string location, string? state) => Assert.Equal(state, MarketSalaries.StateOf(location));

    [Fact]
    public void Uses_the_state_and_falls_back_to_Brazil()
    {
        var inState = MarketSalaries.Find("Desenvolvedor Python", "Campinas, SP, BR");
        var remote = MarketSalaries.Find("Desenvolvedor Python", "BR");

        Assert.Equal("SP", inState?.Area);
        Assert.Equal("Brasil", remote?.Area);
        Assert.True(inState!.Low <= inState.Median && inState.Median <= inState.High);
        Assert.NotEmpty(inState.Period);
    }
}
