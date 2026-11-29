using System.Net;
using System.Net.Http.Json;
using RutaRola.Application.Finanzas;
using RutaRola.Application.Operacion;
using RutaRola.Application.Personas;
using RutaRola.Tests.Infraestructura;

namespace RutaRola.Tests.Finanzas;

/// <summary>Contrataciones esporádicas (un solo cobro por unos días o un trayecto) y estudiantes inhabilitados por falta de pago.</summary>
[Collection(ColeccionBaseDatos.Nombre)]
public class EsporadicasYMoraTests(BaseDatosPrueba bd)
{
    private static string Dia(int dias) => DatosOperacion.Hoy.AddDays(dias).ToString("yyyy-MM-dd");

    private static Dictionary<string, object?> Esporadica(Guid acudienteId, Guid estudianteId, int desde = 0, int hasta = 0,
        string trayecto = "", bool pagoAnticipado = false, decimal valor = 35000)
    {
        var f = DatosFinanzas.Factura(acudienteId, estudianteId, valor: valor);
        f["tipo"] = "ESPORADICA";
        f["fechaInicio"] = Dia(desde);
        f["fechaFin"] = Dia(hasta);
        f["trayecto"] = trayecto;
        f["pagoAnticipado"] = pagoAnticipado;
        f["periodoInicio"] = "";
        f["periodoFin"] = "";
        f["concepto"] = "Ruta esporádica";
        return f;
    }

    private static Task<HttpResponseMessage> ModoMora(HttpClient c, int modo) =>
        c.PutAsJsonAsync("/api/v1/configuracion/operacion.estudiantes_en_mora", new { valor = modo.ToString() }, ClienteApi.Json);

    [Fact]
    public async Task La_esporadica_es_un_solo_cobro_que_vence_al_terminar_el_servicio_y_convive_con_el_contrato_mensual()
    {
        var e = await bd.EscenarioAsync(1);
        var c = e.Admin.Cliente;
        var juan = e.Estudiantes[0];
        var f = await c.CrearAsync<FacturaDto>("facturas", Esporadica(e.Acudiente.Id, juan.Id, 0, 4, "ENTREGA"));
        Assert.Equal("ESPORADICA", f.Tipo);
        Assert.Equal(35000, f.ValorTotal);
        Assert.Equal(DatosOperacion.Hoy.ToString("yyyy-MM"), f.PeriodoInicio);
        Assert.Equal(f.PeriodoInicio, f.PeriodoFin);
        Assert.Equal("ENTREGA", f.Trayecto);
        var cuota = Assert.Single(await (await c.GetAsync($"/api/v1/facturas/{f.Id}/cuotas")).LeerAsync<List<CuotaFacturaDto>>());
        Assert.Equal(DatosOperacion.Hoy.AddDays(4), cuota.FechaLimite);
        Assert.Equal("PENDIENTE", cuota.Estado);

        // Con un contrato mensual sí puede convivir; con otra esporádica en esos días y ese trayecto no.
        (await c.PostAsJsonAsync("/api/v1/facturas", DatosFinanzas.Factura(e.Acudiente.Id, juan.Id), ClienteApi.Json)).EnsureSuccessStatusCode();
        var cruce = await c.PostAsJsonAsync("/api/v1/facturas", Esporadica(e.Acudiente.Id, juan.Id, 2, 6), ClienteApi.Json);
        Assert.Contains("ya tiene la contratación esporádica", await cruce.MensajeErrorAsync(HttpStatusCode.Conflict));
        (await c.PostAsJsonAsync("/api/v1/facturas", Esporadica(e.Acudiente.Id, juan.Id, 2, 6, "RECOGIDA"), ClienteApi.Json)).EnsureSuccessStatusCode();

        var larga = await c.PostAsJsonAsync("/api/v1/facturas", Esporadica(e.Acudiente.Id, juan.Id, 10, 100), ClienteApi.Json);
        Assert.Equal(HttpStatusCode.BadRequest, larga.StatusCode);
    }

    [Fact]
    public async Task El_estudiante_esporadico_solo_viaja_en_sus_dias_y_su_trayecto()
    {
        var e = await bd.EscenarioAsync(3);
        var c = e.Admin.Cliente;
        var samuel = e.Estudiantes[2];
        var valentina = e.Estudiantes[1];
        // Samuel: solo la entrega de hoy. Valentina: desde mañana (hoy aún no viaja).
        await c.CrearAsync<FacturaDto>("facturas", Esporadica(e.Acudiente.Id, samuel.Id, 0, 0, "ENTREGA"));
        await c.CrearAsync<FacturaDto>("facturas", Esporadica(e.Acudiente.Id, valentina.Id, 1, 5));

        var condiciones = await (await c.GetAsync("/api/v1/estudiantes/condiciones")).LeerAsync<CondicionesEstudiantesDto>();
        Assert.True(condiciones.Estudiantes.Single(x => x.EstudianteId == samuel.Id).Esporadico);
        Assert.False(condiciones.Estudiantes.Single(x => x.EstudianteId == samuel.Id).Inhabilitado);

        var ruta = Assert.Single(await (await e.ClienteConductor.GetAsync("/api/v1/recorridos/del-dia")).LeerAsync<List<RutaAsignadaDto>>());
        Assert.Equal(2, ruta.Estudiantes);
        var recogida = await (await e.ClienteConductor.IniciarAsync(e.Asignacion.Id)).LeerAsync<RecorridoDto>(HttpStatusCode.Created);
        Assert.Equal([e.Estudiantes[0].Id], recogida.Paradas.Select(p => p.EstudianteId));
        await e.ClienteConductor.MarcarAsync(recogida.Id, "AUSENTE", e.Estudiantes[0].Id);
        (await e.ClienteConductor.PostAsJsonAsync($"/api/v1/recorridos/{recogida.Id}/finalizar", new { observaciones = "" }, ClienteApi.Json))
            .EnsureSuccessStatusCode();
        var entrega = await (await e.ClienteConductor.IniciarAsync(e.Asignacion.Id, "ENTREGA")).LeerAsync<RecorridoDto>(HttpStatusCode.Created);
        Assert.Equal(new[] { samuel.Id, e.Estudiantes[0].Id }.Order(), entrega.Paradas.Select(p => p.EstudianteId).Order());
    }

    [Fact]
    public async Task En_el_cronograma_el_esporadico_solo_cuenta_los_dias_que_contrato()
    {
        var e = await bd.EscenarioAsync(3);
        var c = e.Admin.Cliente;
        var primero = DatosOperacion.Hoy.AddDays(1);
        while (!ServicioCronograma.EsHabil(primero)) primero = primero.AddDays(1);
        var siguiente = primero.AddDays(1);
        while (!ServicioCronograma.EsHabil(siguiente)) siguiente = siguiente.AddDays(1);
        var desde = primero.DayNumber - DatosOperacion.Hoy.DayNumber;
        // Valentina solo contrató el primer día hábil desde mañana.
        await c.CrearAsync<FacturaDto>("facturas", Esporadica(e.Acudiente.Id, e.Estudiantes[1].Id, desde, desde));

        async Task<int> EstudiantesDel(DateOnly d) =>
            Assert.Single((await (await c.GetAsync($"/api/v1/cronograma/dia?fecha={d:yyyy-MM-dd}")).LeerAsync<DetalleDiaCronogramaDto>()).Rutas).Estudiantes;
        Assert.Equal(3, await EstudiantesDel(primero));
        Assert.Equal(2, await EstudiantesDel(siguiente));
    }

    [Fact]
    public async Task Con_el_parametro_el_estudiante_con_cuota_vencida_no_se_recoge_o_se_recoge_con_alerta()
    {
        var e = await bd.EscenarioAsync(2);
        var c = e.Admin.Cliente;
        var juan = e.Estudiantes[0];
        await c.CrearAsync<FacturaDto>("facturas", DatosFinanzas.Factura(e.Acudiente.Id, juan.Id, DatosFinanzas.Periodo(-3), DatosFinanzas.Periodo(3)));

        // Por defecto (0) no pasa nada.
        var sinRestriccion = await (await c.GetAsync("/api/v1/estudiantes/condiciones")).LeerAsync<CondicionesEstudiantesDto>();
        Assert.Equal(0, sinRestriccion.Modo);
        Assert.DoesNotContain(sinRestriccion.Estudiantes, x => x.Inhabilitado);

        (await ModoMora(c, 1)).EnsureSuccessStatusCode();
        var condicion = (await (await c.GetAsync("/api/v1/estudiantes/condiciones")).LeerAsync<CondicionesEstudiantesDto>())
            .Estudiantes.Single(x => x.EstudianteId == juan.Id);
        Assert.True(condicion.Inhabilitado);
        Assert.Equal("MORA", condicion.Motivo);
        var recogida = await (await e.ClienteConductor.IniciarAsync(e.Asignacion.Id)).LeerAsync<RecorridoDto>(HttpStatusCode.Created);
        Assert.Equal([e.Estudiantes[1].Id], recogida.Paradas.Select(p => p.EstudianteId));
        await e.ClienteConductor.MarcarAsync(recogida.Id, "AUSENTE", e.Estudiantes[1].Id);
        (await e.ClienteConductor.PostAsJsonAsync($"/api/v1/recorridos/{recogida.Id}/finalizar", new { observaciones = "" }, ClienteApi.Json))
            .EnsureSuccessStatusCode();

        (await ModoMora(c, 2)).EnsureSuccessStatusCode();
        var entrega = await (await e.ClienteConductor.IniciarAsync(e.Asignacion.Id, "ENTREGA")).LeerAsync<RecorridoDto>(HttpStatusCode.Created);
        Assert.True(entrega.Paradas.Single(p => p.EstudianteId == juan.Id).InhabilitadoPago);
        Assert.False(entrega.Paradas.Single(p => p.EstudianteId == e.Estudiantes[1].Id).InhabilitadoPago);
    }

    [Fact]
    public async Task El_inhabilitado_no_se_puede_agregar_a_una_ruta_hasta_que_pague()
    {
        var e = await bd.EscenarioAsync(1);
        var c = e.Admin.Cliente;
        var mateo = await c.CrearAsync<EstudianteDto>("estudiantes", DatosCatalogos.Estudiante(e.Acudiente.Id, e.Colegio.Id, primerNombre: "Mateo"));
        // Esporádica que se paga ANTES de la ruta: inhabilitado aunque el parámetro de mora esté apagado.
        var f = await c.CrearAsync<FacturaDto>("facturas", Esporadica(e.Acudiente.Id, mateo.Id, 1, 3, pagoAnticipado: true));
        var ids = new[] { e.Estudiantes[0].Id, mateo.Id };
        var bloqueado = await c.PutAsJsonAsync($"/api/v1/rutas/{e.Ruta.Id}", DatosOperacion.Ruta(e.Colegio.Id, ids, e.Ruta.Codigo), ClienteApi.Json);
        Assert.Contains("inhabilitado por falta de pago", await bloqueado.MensajeErrorAsync(HttpStatusCode.UnprocessableEntity));

        (await c.PostAsJsonAsync("/api/v1/recibos", DatosFinanzas.Recibo(f.Id, f.PeriodoInicio, 35000), ClienteApi.Json)).EnsureSuccessStatusCode();
        (await c.PutAsJsonAsync($"/api/v1/rutas/{e.Ruta.Id}", DatosOperacion.Ruta(e.Colegio.Id, ids, e.Ruta.Codigo), ClienteApi.Json))
            .EnsureSuccessStatusCode();
    }
}
