using System.Globalization;
using System.Security.Claims;
using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Conciliacion;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Policy = PermisoVer)]
[Route("api/finanzas/conciliacion-ventas")]
public sealed class ConciliacionConsultasController(
    IConciliacionConsultas consultas, IConciliacionGestion gestion, IConciliacionRecepcion recepcion,
    ErpRestaurantesAutorizados alcance) : ControllerBase
{
    internal const string PermisoVer = "finanzas.conciliacion-ventas.ver";
    internal const string PermisoImportar = "finanzas.conciliacion-ventas.importar";
    internal const string PermisoResolver = "finanzas.conciliacion-ventas.resolver";
    internal const string PermisoAnular = "finanzas.conciliacion-ventas.anular-lote";
    internal const string PermisoConciliar = "finanzas.conciliacion-ventas.conciliar";
    internal const string PermisoExportar = "finanzas.conciliacion-ventas.exportar";

    [HttpGet("datos-iniciales")]
    public async Task<ActionResult> DatosIniciales([FromQuery] int idPais,
        [FromServices] IOptions<ConciliacionPreparacionOptions> opciones, CancellationToken ct)
    {
        if (UsuarioId is null) return Unauthorized();
        if (idPais <= 0) return BadRequest(ApiResponse<object>.Fail("Selecciona un país."));
        var tiendas = await alcance.ObtenerOpcionesAsync(idPais, Request.Headers.Authorization.ToString(), ct);
        var estados = await consultas.EstadosDeCorteAsync(ct);
        return Ok(ApiResponse<object>.Ok(new
        {
            Tiendas = tiendas, Estados = estados, opciones.Value.MotorHabilitado, opciones.Value.PreparacionHabilitada,
            AlcanceCompletoRequerido = true, TiendasPermitidas = tiendas.Length
        }));
    }

    [HttpGet]
    public Task<ActionResult> Listar([FromQuery] int idPais, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? proveedor = null, [FromQuery] int? estado = null, [FromQuery] DateTime? desde = null,
        [FromQuery] DateTime? hasta = null, CancellationToken ct = default) => ConsultarAsync(idPais,
        permitido => consultas.ListarAsync(permitido with { Page = Math.Clamp(page, 1, 100000), PageSize = Math.Clamp(pageSize, 1, 100),
            Proveedor = proveedor, Estado = estado, Desde = desde, Hasta = hasta }, ct), ct);

    [HttpGet("{id:int}")]
    public Task<ActionResult> Detalle(int id, [FromQuery] int idPais, CancellationToken ct) =>
        ConsultarAsync(idPais, permitido => consultas.ObtenerAsync(id, permitido, ct), ct);

    [HttpGet("{id:int}/progreso")]
    public Task<ActionResult> Progreso(int id, [FromQuery] int idPais, CancellationToken ct) =>
        ConsultarAsync(idPais, permitido => consultas.ProgresoAsync(id, permitido, ct), ct);

    [HttpGet("{id:int}/archivos")]
    public Task<ActionResult> Archivos(int id, [FromQuery] int idPais, CancellationToken ct) =>
        ConsultarAsync(idPais, permitido => consultas.ArchivosAsync(id, permitido, ct), ct);

    [HttpGet("{id:int}/observaciones-tiendas")]
    public Task<ActionResult> Observaciones(int id, [FromQuery] int idPais, CancellationToken ct) =>
        ConsultarAsync(idPais, permitido => consultas.ObservacionesAsync(id, permitido, ct), ct);

    [HttpGet("{id:int}/vistas/{vista}")]
    public Task<ActionResult> Vista(int id, string vista, [FromQuery] int idPais, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, [FromQuery] int? idRestaurante = null, [FromQuery] DateTime? desde = null,
        [FromQuery] DateTime? hasta = null, [FromQuery] string? buscar = null, [FromQuery] bool consolidado = false,
        CancellationToken ct = default) => ConsultarAsync(idPais,
        permitido => consultas.VistaAsync(id, vista.ToUpperInvariant(), idRestaurante, permitido with
        {
            Page = Math.Clamp(page, 1, 100000),
            PageSize = Math.Clamp(pageSize, 1, string.Equals(vista, "DIARIO", StringComparison.OrdinalIgnoreCase) ? 4096 : 1000),
            Desde = desde, Hasta = hasta, Buscar = buscar, Consolidado = consolidado
        }, ct), ct);

    [HttpPost]
    [Authorize(Policy = PermisoImportar)]
    public Task<ActionResult> Crear([FromQuery] int idPais, ConciliacionCrearRequest entrada, CancellationToken ct) =>
        ConsultarAsync(idPais, permitido => gestion.CrearAsync(entrada, permitido, Solicitud(), ct), ct);

    [HttpPost("archivos/analizar")]
    [Authorize(Policy = PermisoImportar)]
    [RequestSizeLimit(42 * 1024 * 1024)]
    public Task<ActionResult> Analizar([FromQuery] int idPais, [FromForm] ArchivosConciliacion entrada, CancellationToken ct) =>
        ConsultarAsync(idPais, async permitido => await gestion.AnalizarAsync(await LeerArchivosAsync(entrada, ct), permitido, ct), ct);

    [HttpPost("archivos/recibir")]
    [Authorize(Policy = PermisoImportar)]
    [RequestSizeLimit(42 * 1024 * 1024)]
    public Task<ActionResult> Recibir([FromQuery] int idPais, [FromForm] ArchivosConciliacion entrada, CancellationToken ct) =>
        ConsultarAsync(idPais, async permitido => await recepcion.RecibirAsync(await LeerArchivosAsync(entrada, ct),
            entrada.FechaInicio, entrada.FechaFin, permitido, Solicitud(), ct), ct);

    [HttpPost("{id:int}/archivos")]
    [Authorize(Policy = PermisoImportar)]
    [RequestSizeLimit(22 * 1024 * 1024)]
    public Task<ActionResult> RecibirEnBorrador(int id, [FromQuery] int idPais,
        [FromForm] ArchivoConciliacion entrada, CancellationToken ct) =>
        ConsultarAsync(idPais, async permitido =>
        {
            if (entrada.Archivo is null || entrada.FechaDocumento == default)
                throw new InvalidOperationException("Selecciona el archivo y confirma su fecha documental.");
            var archivos = await LeerArchivosAsync(new ArchivosConciliacion
            {
                Archivos = [entrada.Archivo],
                FechasDocumento = [entrada.FechaDocumento.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)]
            }, ct);
            return await recepcion.RecibirEnBorradorAsync(id, archivos.Single(), permitido, Solicitud(), ct);
        }, ct);

    [HttpPatch("{id:int}/resultados/{idResultado:long}/revision")]
    [Authorize(Policy = PermisoResolver)]
    public Task<ActionResult> Revisar(int id, long idResultado, [FromQuery] int idPais, ConciliacionRevisionRequest entrada, CancellationToken ct) =>
        ConsultarAsync(idPais, permitido => gestion.RevisarAsync(id, idResultado, entrada, permitido, Solicitud(), ct), ct);

    [HttpPatch("{id:int}/resultados/{idResultado:long}/observacion")]
    [Authorize(Policy = PermisoResolver)]
    public Task<ActionResult> GuardarObservacionPartida(
        int id, long idResultado, [FromQuery] int idPais, ConciliacionObservacionRequest entrada, CancellationToken ct) =>
        ConsultarAsync(idPais, permitido => gestion.GuardarObservacionPartidaAsync(id, idResultado, entrada, permitido, Solicitud(), ct), ct);

    [HttpPatch("{id:int}/observaciones-tiendas/{idRestaurante:int}")]
    [Authorize(Policy = PermisoResolver)]
    public Task<ActionResult> GuardarObservacionTienda(
        int id, int idRestaurante, [FromQuery] int idPais, ConciliacionObservacionRequest entrada, CancellationToken ct) =>
        ConsultarAsync(idPais, permitido => gestion.GuardarObservacionTiendaAsync(id, idRestaurante, entrada, permitido, Solicitud(), ct), ct);

    [HttpPost("{id:int}/reprocesar")]
    [Authorize(Policy = PermisoConciliar)]
    public Task<ActionResult> Reprocesar(int id, [FromQuery] int idPais, ConciliacionReprocesoRequest entrada, CancellationToken ct) =>
        ConsultarAsync(idPais, permitido => gestion.ReprocesarAsync(id, entrada.IdentificadorOperacion, permitido, Solicitud(), ct), ct);

    [HttpPost("{id:int}/anular")]
    [Authorize(Policy = PermisoAnular)]
    public Task<ActionResult> Anular(int id, [FromQuery] int idPais, ConciliacionAnularRequest entrada, CancellationToken ct) =>
        ConsultarAsync(idPais, permitido => gestion.AnularAsync(id, entrada.Motivo, permitido, Solicitud(), ct), ct);

    [HttpGet("{id:int}/excel")]
    [Authorize(Policy = PermisoExportar)]
    public async Task<ActionResult> Exportar(int id, [FromQuery] int idPais, [FromQuery] int? idRestaurante,
        [FromQuery] DateTime? desde, [FromQuery] DateTime? hasta, [FromQuery] bool consolidado, CancellationToken ct)
    {
        if (UsuarioId is null) return Unauthorized();
        if (idPais <= 0) return BadRequest(ApiResponse<object>.Fail("Selecciona un país."));

        try
        {
            var tiendas = await alcance.ObtenerAsync(idPais, Request.Headers.Authorization.ToString(), ct);
            var permitido = new AlcanceConciliacion(idPais, tiendas, Desde: desde, Hasta: hasta, Consolidado: consolidado);
            var solicitud = Solicitud();
            Response.Headers.Append("Vary", "Accept");
            if (Request.GetTypedHeaders().Accept?.Any(x => x.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
                && x.Quality != 0) == true)
            {
                await DescargaExcelConciliacion.EnviarAsync(HttpContext,
                    token => consultas.ExportAsync(id, idRestaurante, permitido, solicitud, token), TimeSpan.FromSeconds(10), ct);
                return new EmptyResult();
            }

            var archivo = await consultas.ExportAsync(id, idRestaurante, permitido, solicitud, ct);
            return File(archivo.Contenido, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", archivo.NombreArchivo);
        }
        catch (KeyNotFoundException) when (!Response.HasStarted)
        {
            return CorteNoEncontrado();
        }
        catch (InvalidOperationException ex) when (!Response.HasStarted)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
    }

    private int? UsuarioId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var id) ? id : null;

    private ContextoOperacion Solicitud() => new(UsuarioId, HttpContext.Connection.RemoteIpAddress?.ToString(), HttpContext.TraceIdentifier);

    private async Task<ActionResult> ConsultarAsync<T>(int idPais, Func<AlcanceConciliacion, Task<T>> consultar, CancellationToken ct)
    {
        if (UsuarioId is null)
            return Unauthorized(ApiResponse<T>.Fail("La sesión no es válida."));
        if (idPais <= 0)
            return BadRequest(ApiResponse<T>.Fail("Selecciona un país."));

        try
        {
            var tiendas = await alcance.ObtenerAsync(idPais, Request.Headers.Authorization.ToString(), ct);
            var resultado = await consultar(new AlcanceConciliacion(idPais, tiendas));
            return resultado is null ? CorteNoEncontrado() : Ok(ApiResponse<T>.Ok(resultado));
        }
        catch (KeyNotFoundException)
        {
            return CorteNoEncontrado();
        }
        catch (ConciliacionConflictoException ex)
        {
            return Conflict(ApiResponse<T>.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<T>.Fail(ex.Message));
        }
    }

    private NotFoundObjectResult CorteNoEncontrado() =>
        NotFound(ApiResponse<object>.Fail("Corte no encontrado o fuera de tu alcance."));

    private static async Task<IReadOnlyList<ConciliacionCrudoEntrada>> LeerArchivosAsync(ArchivosConciliacion solicitud, CancellationToken ct)
    {
        const long maximoBytesArchivo = 20L * 1024 * 1024;
        if (solicitud.Archivos.Count is < 1 or > 2 || solicitud.Archivos.Any(archivo => archivo.Length is <= 0 or > maximoBytesArchivo)
            || solicitud.Archivos.Sum(archivo => archivo.Length) > 2 * maximoBytesArchivo)
            throw new InvalidOperationException("Selecciona Visa, Credomatic o ambos. Se admiten dos archivos de hasta 20 MB cada uno.");
        if (solicitud.FechasDocumento.Count != 0 && solicitud.FechasDocumento.Count != solicitud.Archivos.Count)
            throw new InvalidOperationException("Las fechas documentales no corresponden a los archivos enviados.");

        var archivos = new List<ConciliacionCrudoEntrada>();
        for (var i = 0; i < solicitud.Archivos.Count; i++)
        {
            var original = solicitud.Archivos[i];
            var fechaTexto = solicitud.FechasDocumento.ElementAtOrDefault(i);
            DateTime? fecha = null;
            if (!string.IsNullOrWhiteSpace(fechaTexto))
            {
                if (!DateTime.TryParseExact(fechaTexto, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fechaValida))
                    throw new InvalidOperationException("La fecha documental confirmada no es válida.");
                fecha = fechaValida;
            }

            await using var flujo = original.OpenReadStream();
            var contenido = new byte[checked((int)original.Length)];
            await flujo.ReadExactlyAsync(contenido, ct);
            archivos.Add(new(original.FileName, contenido, fecha));
        }
        return archivos;
    }

    public sealed class ArchivosConciliacion
    {
        public List<IFormFile> Archivos { get; init; } = [];
        public List<string> FechasDocumento { get; init; } = [];
        public DateTime FechaInicio { get; init; }
        public DateTime FechaFin { get; init; }
    }

    public sealed class ArchivoConciliacion
    {
        public IFormFile? Archivo { get; init; }
        public DateTime FechaDocumento { get; init; }
    }
}
