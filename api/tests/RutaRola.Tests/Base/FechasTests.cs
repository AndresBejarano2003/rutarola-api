using RutaRola.Application.Comun;

namespace RutaRola.Tests.Base;

/// <summary>Formato de fechas de los correos: hora de Colombia, no UTC.</summary>
public class FechasTests
{
    [Theory]
    [InlineData("2026-12-03T05:04:00Z", "3 dic 2026, 12:04 a. m.")]
    [InlineData("2026-12-03T04:59:00Z", "2 dic 2026, 11:59 p. m.")]
    [InlineData("2026-01-15T17:30:00Z", "15 ene 2026, 12:30 p. m.")]
    [InlineData("2026-06-01T13:05:00Z", "1 jun 2026, 8:05 a. m.")]
    public void FechaHoraEnColombia(string utc, string esperado) =>
        Assert.Equal(esperado, Fechas.FechaHora(DateTime.Parse(utc, null, System.Globalization.DateTimeStyles.AdjustToUniversal)));
}
