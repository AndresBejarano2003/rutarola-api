using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RutaRola.Api.Seguridad;
using RutaRola.Application.Comun;
using RutaRola.Application.Comunicacion;
using RutaRola.Application.Finanzas;
using RutaRola.Domain.Enums;
using RutaRola.Tests.Infraestructura;

namespace RutaRola.Tests.Comunicacion;

/// <summary>Reglas puras de las plantillas de Meta (sin base de datos).</summary>
public class PlantillasWhatsappTests
{
    private static JsonElement Json(string texto) => JsonDocument.Parse(texto).RootElement;

    [Fact]
    public void Una_plantilla_aprobada_con_parametros_con_nombre_es_compatible()
    {
        var p = PlantillasWhatsapp.Analizar(Json("""
            {"name":"recordatorio_pago","language":"es_CO","status":"APPROVED","category":"UTILITY","parameter_format":"NAMED",
             "components":[{"type":"HEADER","format":"TEXT","text":"Recordatorio de pago"},
                           {"type":"BODY","text":"Hola {{acudiente}}, {{empresa}} recuerda el pago de {{mes}} de {{estudiante}} por {{valor}} hasta el {{fecha_limite}}. {{mes}}"},
                           {"type":"FOOTER","text":"RutaRola"}]}
            """));
        Assert.NotNull(p);
        Assert.True(p.Compatible, p.Motivo);
        Assert.Equal(["acudiente", "empresa", "mes", "estudiante", "valor", "fecha_limite"], p.Variables);
        Assert.StartsWith("Hola {acudiente}, {empresa} recuerda", p.Texto);
        Assert.Equal(("recordatorio_pago", "es_CO", "UTILITY"), (p.Nombre, p.Idioma, p.Categoria));
    }

    [Theory]
    [InlineData("""{"name":"a","language":"es","status":"APPROVED","parameter_format":"POSITIONAL","components":[{"type":"BODY","text":"Hola {{1}}"}]}""", "numerados")]
    [InlineData("""{"name":"a","language":"es","status":"APPROVED","parameter_format":"NAMED","components":[{"type":"BODY","text":"Hola {{nombre}}"}]}""", "{{nombre}}")]
    [InlineData("""{"name":"a","language":"es","status":"APPROVED","parameter_format":"NAMED","components":[{"type":"HEADER","text":"Hola {{acudiente}}"},{"type":"BODY","text":"Pago"}]}""", "encabezado")]
    [InlineData("""{"name":"a","language":"es","status":"APPROVED","components":[{"type":"BODY","text":"Pago"},{"type":"BUTTONS","buttons":[{"type":"URL","url":"https://x.co/{{1}}"}]}]}""", "botones")]
    public void Las_plantillas_que_rutarola_no_puede_llenar_dicen_por_que(string json, string motivo)
    {
        var p = PlantillasWhatsapp.Analizar(Json(json))!;
        Assert.False(p.Compatible);
        Assert.Contains(motivo, p.Motivo);
    }

    [Fact]
    public void Una_plantilla_sin_variables_es_compatible_y_las_no_aprobadas_se_omiten()
    {
        Assert.True(PlantillasWhatsapp.Analizar(Json("""{"name":"a","language":"es","status":"APPROVED","components":[{"type":"BODY","text":"Hola"}]}"""))!.Compatible);
        Assert.Null(PlantillasWhatsapp.Analizar(Json("""{"name":"a","language":"es","status":"PENDING","components":[]}""")));
    }

    [Theory]
    [InlineData("3001234567", "573001234567")]
    [InlineData("300 123 4567", "573001234567")]
    [InlineData("+57 300-123-4567", "573001234567")]
    [InlineData("0057 3001234567", "573001234567")]
    [InlineData("+1 305 555 0100", "13055550100")]
    [InlineData("6017654321", null)]
    [InlineData("12345", null)]
    [InlineData("", null)]
    public void El_telefono_se_lleva_al_formato_de_meta(string telefono, string? esperado) =>
        Assert.Equal(esperado, PlantillasWhatsapp.Telefono(telefono));

    [Fact]
    public void La_firma_del_webhook_se_verifica_con_la_clave_de_la_app()
    {
        var cuerpo = "{\"a\":1}"u8.ToArray();
        var firma = "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData("secreto"u8.ToArray(), cuerpo));
        Assert.True(PlantillasWhatsapp.FirmaValida(cuerpo, firma, "secreto"));
        Assert.True(PlantillasWhatsapp.FirmaValida(cuerpo, firma.ToUpperInvariant().Replace("SHA256=", "sha256="), "secreto"));
        Assert.False(PlantillasWhatsapp.FirmaValida(cuerpo, firma, "otro"));
        Assert.False(PlantillasWhatsapp.FirmaValida(cuerpo, null, "secreto"));
        Assert.False(PlantillasWhatsapp.FirmaValida(cuerpo, firma, ""));
    }

    [Fact]
    public void Los_estados_solo_avanzan_y_fallido_gana()
    {
        Assert.True(PlantillasWhatsapp.Avanza(EstadoMensaje.Enviado, EstadoMensaje.Entregado));
        Assert.True(PlantillasWhatsapp.Avanza(EstadoMensaje.Entregado, EstadoMensaje.Leido));
        Assert.False(PlantillasWhatsapp.Avanza(EstadoMensaje.Leido, EstadoMensaje.Entregado));
        Assert.True(PlantillasWhatsapp.Avanza(EstadoMensaje.Entregado, EstadoMensaje.Fallido));
        Assert.False(PlantillasWhatsapp.Avanza(EstadoMensaje.Fallido, EstadoMensaje.Leido));
    }
}

[Collection(ColeccionBaseDatos.Nombre)]
public class WhatsappMetaTests(BaseDatosPrueba bd)
{
    private Task<T> ComoProcesoAsync<T>(Guid empresa, Func<IServiceProvider, Task<T>> accion) => bd.EnScope(sp =>
    {
        sp.GetRequiredService<ContextoUsuarioHttp>().Usar(new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(Reclamos.IdEmpresa, empresa.ToString())], "ProcesoServidor")));
        return accion(sp);
    });

    private static HttpRequestMessage Evento(string json, string secreto = BaseDatosPrueba.SecretoAppWhatsapp)
    {
        var cuerpo = Encoding.UTF8.GetBytes(json);
        var solicitud = new HttpRequestMessage(HttpMethod.Post, "/api/v1/whatsapp/eventos") { Content = new ByteArrayContent(cuerpo) };
        solicitud.Content.Headers.ContentType = new("application/json");
        solicitud.Headers.Add("X-Hub-Signature-256", "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto), cuerpo)));
        return solicitud;
    }

    private static string Estado(string id, string estado, string errores = "") =>
        $$$"""{"object":"whatsapp_business_account","entry":[{"id":"1","changes":[{"field":"messages","value":{"messaging_product":"whatsapp","statuses":[{"id":"{{{id}}}","status":"{{{estado}}}","recipient_id":"573001234567"{{{errores}}}}]}}]}]}""";

    [Fact]
    public async Task La_verificacion_del_webhook_devuelve_el_reto_solo_con_el_token_correcto()
    {
        var c = bd.Api.CreateClient();
        var ok = await c.GetAsync($"/api/v1/whatsapp/eventos?hub.mode=subscribe&hub.verify_token={BaseDatosPrueba.TokenVerificacionWhatsapp}&hub.challenge=12345");
        Assert.Equal((HttpStatusCode.OK, "12345"), (ok.StatusCode, await ok.Content.ReadAsStringAsync()));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await c.GetAsync("/api/v1/whatsapp/eventos?hub.mode=subscribe&hub.verify_token=otro&hub.challenge=12345")).StatusCode);
    }

    [Fact]
    public async Task El_webhook_actualiza_el_estado_del_mensaje_y_rechaza_firmas_invalidas()
    {
        var admin = await bd.AdminNuevoAsync();
        var c = admin.Cliente;
        var (_, acudiente, estudiante) = await c.CrearEstudianteAsync();
        var factura = await c.CrearAsync<FacturaDto>("facturas", DatosFinanzas.Factura(acudiente.Id, estudiante.Id));
        await c.CrearAsync<ProgramacionDto>("programaciones", DatosFinanzas.Programacion(factura.Id, dia: DatosOperacion.Hoy.Day));
        Assert.Equal(1, await ComoProcesoAsync(admin.Empresa.Id, sp => sp.GetRequiredService<ServicioCobros>().EnviarRecordatoriosAsync()));
        string idExterno = await bd.EnScope(async sp =>
        {
            var db = sp.GetRequiredService<IBaseDatos>();
            db.UsarModoSistema();
            return await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
                db.MensajesWhatsapp.Where(m => m.IdAcudiente == acudiente.Id).Select(m => m.IdExterno!));
        });

        var anonimo = bd.Api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.SendAsync(Evento(Estado(idExterno, "read"), "otro"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonimo.SendAsync(Evento(Estado(idExterno, "read")))).StatusCode);
        // Llega tarde el "entregado": no retrocede.
        Assert.Equal(HttpStatusCode.OK, (await anonimo.SendAsync(Evento(Estado(idExterno, "delivered")))).StatusCode);
        // Un id que no es de RutaRola se ignora.
        Assert.Equal(HttpStatusCode.OK, (await anonimo.SendAsync(Evento(Estado("wamid.otro", "failed")))).StatusCode);

        var mensaje = Assert.Single((await (await c.GetAsync("/api/v1/mensajes-whatsapp")).LeerAsync<ListaPaginada<MensajeWhatsappDto>>()).Items);
        Assert.Equal(EstadoMensaje.Leido, mensaje.Estado);

        Assert.Equal(HttpStatusCode.OK, (await anonimo.SendAsync(Evento(Estado(idExterno, "failed", ""","errors":[{"code":131026,"title":"x"}]""")))).StatusCode);
        mensaje = Assert.Single((await (await c.GetAsync("/api/v1/mensajes-whatsapp")).LeerAsync<ListaPaginada<MensajeWhatsappDto>>()).Items);
        Assert.Equal(EstadoMensaje.Fallido, mensaje.Estado);
    }

    [Fact]
    public async Task La_programacion_guarda_la_plantilla_de_meta_y_el_canal_simulado_no_la_exige()
    {
        var admin = await bd.AdminNuevoAsync();
        var c = admin.Cliente;
        var (_, acudiente, estudiante) = await c.CrearEstudianteAsync();
        var factura = await c.CrearAsync<FacturaDto>("facturas", DatosFinanzas.Factura(acudiente.Id, estudiante.Id));
        var datos = DatosFinanzas.Programacion(factura.Id, whatsapp: [new
        {
            id = Guid.NewGuid().ToString(), asunto = "", cuerpo = "Hola {acudiente}", adjuntos = Array.Empty<object>(), estado = "EN_USO",
            plantillaMeta = "recordatorio_pago", idiomaMeta = "es_CO",
        }]);
        var p = await c.CrearAsync<ProgramacionDto>("programaciones", datos);
        Assert.Equal(("recordatorio_pago", "es_CO"), (p.MensajesWhatsapp[0].PlantillaMeta, p.MensajesWhatsapp[0].IdiomaMeta));

        var invalida = DatosFinanzas.Programacion(factura.Id, whatsapp: [new
        {
            id = Guid.NewGuid().ToString(), asunto = "", cuerpo = "Hola", adjuntos = Array.Empty<object>(), estado = "EN_USO",
            plantillaMeta = "Recordatorio Pago", idiomaMeta = "es",
        }]);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync($"/api/v1/programaciones/{p.Id}", invalida, ClienteApi.Json)).StatusCode);

        var plantillas = await (await c.GetAsync("/api/v1/whatsapp/plantillas")).LeerAsync<PlantillasWhatsappDisponiblesDto>();
        Assert.Equal(("SIMULADO", 0), (plantillas.Modo, plantillas.Plantillas.Count));
    }
}
