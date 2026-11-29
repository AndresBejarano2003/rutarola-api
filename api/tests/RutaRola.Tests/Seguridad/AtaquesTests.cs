using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RutaRola.Application.Autenticacion;
using RutaRola.Application.Personas;
using RutaRola.Tests.Infraestructura;

namespace RutaRola.Tests.Seguridad;

/// <summary>
/// Ataques comunes contra el API: inyección SQL (búsquedas, login, rutas y datos guardados), encabezados de seguridad
/// y bloqueo por usuario tras contraseñas equivocadas. Todas las consultas van por EF Core (parámetros), nunca SQL armado.
/// </summary>
[Collection(ColeccionBaseDatos.Nombre)]
public class AtaquesTests(BaseDatosPrueba bd)
{
    public static readonly TheoryData<string> Inyecciones =
    [
        "' OR '1'='1",
        "'; DROP TABLE estudiantes; --",
        "\" OR 1=1 --",
        "1); DELETE FROM usuarios; --",
        "' UNION SELECT usuario, contrasena_hash FROM usuarios --",
        "%' OR id_empresa IS NOT NULL OR '%'='",
        "\\'; SELECT pg_sleep(5); --",
        "_%",
    ];

    [Theory]
    [MemberData(nameof(Inyecciones))]
    public async Task Las_busquedas_tratan_la_inyeccion_SQL_como_texto(string ataque)
    {
        var a = await bd.AdminNuevoAsync();
        await a.Cliente.CrearEstudianteAsync();
        // Otra empresa con datos: nada de ella puede aparecer.
        var b = await bd.AdminNuevoAsync();
        await b.Cliente.CrearEstudianteAsync();

        var texto = Uri.EscapeDataString(ataque);
        foreach (var recurso in new[] { "estudiantes", "acudientes", "colegios", "empleados", "vehiculos", "rutas", "facturas", "recibos", "cotizaciones" })
        {
            var inicio = DateTime.UtcNow;
            var respuesta = await a.Cliente.GetAsync($"/api/v1/{recurso}?texto={texto}&pagina=1&tamano=50");
            Assert.True(respuesta.StatusCode == HttpStatusCode.OK, $"{recurso}: {(int)respuesta.StatusCode}");
            var cuerpo = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync()).RootElement;
            Assert.Equal(0, cuerpo.GetProperty("total").GetInt32());
            Assert.True(DateTime.UtcNow - inicio < TimeSpan.FromSeconds(4), $"{recurso}: pg_sleep no debe ejecutarse");
        }
        // Las tablas siguen ahí y con sus datos.
        var lista = JsonDocument.Parse(await a.Cliente.GetStringAsync("/api/v1/estudiantes?pagina=1&tamano=50")).RootElement;
        Assert.Equal(1, lista.GetProperty("total").GetInt32());
    }

    [Theory]
    [MemberData(nameof(Inyecciones))]
    public async Task El_login_no_se_salta_con_inyeccion_SQL(string ataque)
    {
        var cliente = bd.Api.CreateClient();
        foreach (var (usuario, contrasena) in new[] { (ataque, "x"), (ClienteApi.Unico("nadie"), ataque), (ataque, ataque) })
        {
            var respuesta = await cliente.PostAsJsonAsync("/api/v1/auth/login", new { usuario, contrasena }, ClienteApi.Json);
            Assert.True(respuesta.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest,
                $"{usuario} / {contrasena}: {(int)respuesta.StatusCode}");
        }
    }

    [Fact]
    public async Task Los_textos_con_SQL_se_guardan_tal_cual_y_los_ids_malformados_no_llegan_a_la_base()
    {
        var a = await bd.AdminNuevoAsync();
        var datos = DatosCatalogos.Acudiente(ClienteApi.Unico("acu"), primerNombre: "Robert'); DROP TABLE acudientes;--");
        var creado = await a.Cliente.CrearAsync<AcudienteDto>("acudientes", datos);
        var leido = await (await a.Cliente.GetAsync($"/api/v1/acudientes/{creado.Id}")).LeerAsync<AcudienteDto>();
        Assert.Equal("Robert'); DROP TABLE acudientes;--", leido.PrimerNombre);
        var buscado = JsonDocument.Parse(await a.Cliente.GetStringAsync($"/api/v1/acudientes?texto={Uri.EscapeDataString("DROP TABLE")}")).RootElement;
        Assert.Equal(1, buscado.GetProperty("total").GetInt32());

        foreach (var id in new[] { "1%20OR%201=1", "'%3B--", Guid.Empty + "'" })
        {
            var r = await a.Cliente.GetAsync($"/api/v1/acudientes/{id}");
            Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, $"{id}: {(int)r.StatusCode}");
        }
        // Un filtro de enumeración con SQL es un 400 de validación, no un error del servidor.
        var estado = await a.Cliente.GetAsync($"/api/v1/acudientes?estado={Uri.EscapeDataString("ACTIVO' OR 1=1--")}");
        Assert.True((int)estado.StatusCode < 500, $"estado: {(int)estado.StatusCode}");
    }

    [Fact]
    public async Task Las_respuestas_llevan_encabezados_de_seguridad_y_no_revelan_el_servidor()
    {
        var respuesta = await bd.Api.CreateClient().GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
        Assert.Equal("nosniff", respuesta.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", respuesta.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", respuesta.Headers.GetValues("Referrer-Policy").Single());
        Assert.Contains("frame-ancestors 'none'", respuesta.Headers.GetValues("Content-Security-Policy").Single());
        Assert.False(respuesta.Headers.Contains("Server"));
    }

    [Fact]
    public async Task Muchas_contrasenas_equivocadas_bloquean_el_usuario_aunque_luego_acierte()
    {
        var a = await bd.AdminNuevoAsync();
        var acudiente = await a.Cliente.CrearAcudienteAsync();
        var cliente = bd.Api.CreateClient();
        for (var i = 0; i < IntentosFallidos.Maximo; i++)
        {
            var mal = await cliente.PostAsJsonAsync("/api/v1/auth/login", new { usuario = acudiente.Usuario, contrasena = $"mala-{i}" }, ClienteApi.Json);
            Assert.Equal(HttpStatusCode.Unauthorized, mal.StatusCode);
        }
        var bloqueado = await cliente.PostAsJsonAsync("/api/v1/auth/login", new { usuario = acudiente.Usuario, contrasena = "Clave-123" }, ClienteApi.Json);
        Assert.Equal(IntentosFallidos.Mensaje, await bloqueado.MensajeErrorAsync(HttpStatusCode.Unauthorized));
        // Otro usuario no se afecta.
        var otro = await a.Cliente.CrearAcudienteAsync();
        await bd.LoginAsync(otro.Usuario, "Clave-123");
    }
}
