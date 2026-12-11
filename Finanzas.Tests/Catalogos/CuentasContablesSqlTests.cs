using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Common;
using Finanzas.Infrastructure.Catalogos;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;

namespace Finanzas.Tests.Catalogos;

public sealed class CuentasContablesSqlTests
{
    [Fact]
    public async Task UsaUbicacionesDelErpYConfirmaCuentasVinculosYAuditoriaEnFinanzas()
    {
        if (Environment.GetEnvironmentVariable("BELL_RUN_CUENTAS_SQL_TESTS") != "1") return;

        await using var db = new BasePrueba();
        await db.InicializarAsync();
        using var administracion = new AdministracionPrueba();
        var erp = new ErpInternalApiClient(administracion, NullLogger<ErpInternalApiClient>.Instance);
        var cuentas = new CuentasContablesSql(db, erp, NullLogger<CuentasContablesSql>.Instance);
        var actor = new ContextoOperacion(15, "127.0.0.1", "correlacion-prueba");

        var norte = await cuentas.GuardarAsync(null, new(5, "502", "Movilidad", 12, [1]), actor, default);
        var central = await cuentas.GuardarAsync(null, new(6, "501", "Combustible", null, null), actor, default);
        Assert.Equal("Bodega Norte", norte!.NombreUbicacion);
        Assert.Single(norte.TiposGastoVinculados);
        await Assert.ThrowsAsync<InvalidOperationException>(() => cuentas.GuardarAsync(null, new(5, "502 ", "Duplicada", null, null), actor, default));

        var actualizada = await cuentas.GuardarAsync(central!.IdCuentaContable,
            new(6, "501", "Combustible nuevo", 12, [1]), actor, default);
        Assert.Single(actualizada!.TiposGastoVinculados);
        Assert.Empty((await cuentas.ObtenerAsync(norte.IdCuentaContable, default))!.TiposGastoVinculados);
        Assert.Equal(0, (await cuentas.CambiarEstadoAsync(norte.IdCuentaContable, 0, actor, default))!.Estado);

        var rechazado = await cuentas.ImportarAsync([
            new(2, 6, "503", "Importada", 12, [1], true),
            new(3, 6, "504", "Tipo inexistente", 12, [99], true)
        ], actor, default);
        Assert.Equal(1, rechazado.ConError);
        Assert.Equal(0, rechazado.Creadas);
        Assert.Single((await cuentas.ObtenerAsync(central.IdCuentaContable, default))!.TiposGastoVinculados);

        var importacion = await cuentas.ImportarAsync([new(2, 6, "503", "Importada", 12, [1], true)], actor, default);
        Assert.Equal(1, importacion.Creadas);
        var reintento = await cuentas.ImportarAsync([new(2, 6, "503", "Importada", 12, [1], true)], actor, default);
        Assert.Equal(1, reintento.Actualizadas);
        var sinVinculos = await cuentas.ImportarAsync([new(2, 6, "503", "Cambia solo descripción", null, null, false)], actor, default);
        Assert.Equal(1, sinVinculos.Actualizadas);

        await using var lectura = db.CreateConnection();
        Assert.Equal(3, await lectura.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM finanzas.CuentaContable"));
        Assert.Equal("503", await VinculoAsync(lectura));
        Assert.Equal(7, await lectura.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM finanzas.AuditoriaFinanciera WHERE usuarioAccion=15 AND correlationId='correlacion-prueba'"));
        Assert.Equal("12", await lectura.ExecuteScalarAsync<string>("SELECT JSON_VALUE(detalleJson, '$.idUnidadOrganizacional') FROM finanzas.AuditoriaFinanciera WHERE accion='ACTUALIZAR'"));

        await lectura.ExecuteAsync("ALTER TABLE finanzas.AuditoriaFinanciera WITH NOCHECK ADD CONSTRAINT CK_Prueba_NoCrear CHECK (accion <> 'CREAR')");
        await Assert.ThrowsAsync<SqlException>(() => cuentas.GuardarAsync(null, new(6, "504", "Revierte", 12, [1]), actor, default));
        Assert.Equal(0, await lectura.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM finanzas.CuentaContable WHERE numeroCuenta='504'"));
        Assert.Equal("503", await VinculoAsync(lectura));
    }

    private static Task<string?> VinculoAsync(DbConnection conexion) => conexion.ExecuteScalarAsync<string>("""
        SELECT c.numeroCuenta FROM finanzas.TipoGastoCuentaContable t
        JOIN finanzas.CuentaContable c ON c.idCuentaContable=t.idCuentaContable
        WHERE t.idUnidadOrganizacional=12 AND t.idDescripcionLiquidacion=1;
        """);

    private sealed class BasePrueba : IFinanceDbConnectionFactory, IAsyncDisposable
    {
        private readonly string _nombre = $"BcCuentasTest_{Guid.NewGuid():N}";
        private const string Master = @"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=true;TrustServerCertificate=true;Pooling=false";
        private bool _creada;

        public DbConnection CreateConnection() => new SqlConnection(new SqlConnectionStringBuilder(Master) { InitialCatalog = _nombre }.ConnectionString);

        public async Task InicializarAsync()
        {
            await using var master = new SqlConnection(Master);
            await master.ExecuteAsync($"CREATE DATABASE [{_nombre}]");
            _creada = true;
            await using var conexion = CreateConnection();
            await conexion.ExecuteAsync("CREATE SCHEMA finanzas");
            await conexion.ExecuteAsync("""
                CREATE TABLE finanzas.CuentaContable (idCuentaContable int IDENTITY PRIMARY KEY, idUbicacion int NOT NULL,
                    numeroCuenta varchar(50) NOT NULL, descripcionCuenta varchar(255) NOT NULL, tipo varchar(20) NOT NULL,
                    estado bit NOT NULL, creadoPor int NOT NULL, fechaCreado datetime2 NOT NULL, modificadoPor int NULL, fechaModificado datetime2 NULL,
                    CONSTRAINT UX_CuentaContable_Ubicacion_Cuenta UNIQUE (idUbicacion, numeroCuenta));
                CREATE TABLE finanzas.TipoLiquidacion (idTipoLiquidacion int PRIMARY KEY, codigo varchar(50) NOT NULL, estado bit NOT NULL);
                CREATE TABLE finanzas.DescripcionLiquidacion (idDescripcionLiquidacion int PRIMARY KEY, idTipoLiquidacion int NOT NULL,
                    nombre varchar(150) NOT NULL, estado bit NOT NULL);
                CREATE TABLE finanzas.TipoGastoCuentaContable (idDescripcionLiquidacion int NOT NULL, idUnidadOrganizacional int NOT NULL,
                    idCuentaContable int NOT NULL REFERENCES finanzas.CuentaContable(idCuentaContable), PRIMARY KEY (idDescripcionLiquidacion, idUnidadOrganizacional));
                CREATE TABLE finanzas.AuditoriaFinanciera (modulo varchar(80) NOT NULL, entidad varchar(80) NOT NULL, idRegistro varchar(80) NOT NULL,
                    accion varchar(80) NOT NULL, descripcion varchar(500) NULL, estadoAnteriorJson nvarchar(max) NULL, estadoNuevoJson nvarchar(max) NULL,
                    detalleJson nvarchar(max) NULL, usuarioAccion int NULL, fechaAccion datetime2 NOT NULL, ipOrigen varchar(45) NULL, correlationId varchar(100) NULL);
                INSERT finanzas.TipoLiquidacion VALUES (1,'VIATICO_BODEGA',1);
                INSERT finanzas.DescripcionLiquidacion VALUES (1,1,'Transporte',1);
                """);
        }

        public async ValueTask DisposeAsync()
        {
            if (!_creada) return;
            await using var master = new SqlConnection(Master);
            await master.ExecuteAsync($"ALTER DATABASE [{_nombre}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_nombre}]");
        }
    }

    private sealed class AdministracionPrueba : IHttpClientFactory, IDisposable
    {
        private readonly HttpClient _cliente = new(new RespuestaAdministracion()) { BaseAddress = new Uri("http://erp.test/") };

        public HttpClient CreateClient(string name) => _cliente;
        public void Dispose() => _cliente.Dispose();

        private sealed class RespuestaAdministracion : HttpMessageHandler
        {
            private sealed record Ubicacion(int IdUbicacion, string CodigoUbicacion, string Nombre, int IdTipoUbicacion, int Estado);

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Assert.Equal("/api/internal/finanzas/cuentas-contables/ubicaciones", request.RequestUri!.AbsolutePath);
                Ubicacion[] ubicaciones = [new(5, "5", "Bodega Norte", 2, 1), new(6, "6", "Bodega Central", 2, 1)];
                var dato = string.IsNullOrEmpty(request.RequestUri.Query) ? ubicaciones : ubicaciones.Where(x => $"?idUbicacion={x.IdUbicacion}" == request.RequestUri.Query);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { Success = true, Data = dato }) });
            }
        }
    }
}
