using System.Data.Common;
using Dapper;
using Finanzas.Api.Controllers.Internal;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Catalogos;
using Finanzas.Infrastructure.Catalogos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Finanzas.Tests.Catalogos;

public sealed class CatalogoProductosSqlTests
{
    [Fact]
    public async Task ImportaPorPaisSinDuplicarYFacturaUsaElIdMaestro()
    {
        if (Environment.GetEnvironmentVariable("BELL_RUN_PRODUCTOS_SQL_TESTS") != "1") return;

        await using var db = new BasePrueba();
        await db.InicializarAsync();
        var catalogo = new CatalogoProductosSql(db);
        var controlador = new CatalogoProductosInternalController(catalogo);

        var gt = await catalogo.CrearAsync(new(new("Producto GT", null, 13780, null, false, true, true, 1, false), 9), default);
        var lote = new ImportacionCatalogoProductos(2, 9, [
            new(13780, " Producto SV ", " Abrev ", " m "),
            new(13780, "Repetido", null, "R"),
            new(13781, "Receta", null, "R"),
        ]);
        var importacion = Assert.IsType<OkObjectResult>((await controlador.Importar(lote, default)).Result);
        var guardados = Assert.IsType<Finanzas.Application.Common.ApiResponse<ResultadoImportacionProductos>>(importacion.Value);
        Assert.Equal(new[] { 13780, 13781 }, guardados.Data!.CodigosInsertados);
        var reintento = await catalogo.ImportarAsync(lote with { Productos = [new(13780, "Cambio", null, "R")] }, default);
        Assert.Equal(0, reintento.InsertedRecords);
        Assert.Equal(1, reintento.SkippedRecords);

        var sv = Assert.Single((await catalogo.ListarAsync(new(IdPais: 2, SearchTerm: "Abrev"), default)).Items);
        Assert.Equal("Producto SV", sv.Nombre);
        Assert.False(sv.Receta);
        Assert.True(sv.Modificador);
        Assert.NotEqual(gt.IdProducto, sv.IdProducto);
        Assert.True(Assert.Single(await catalogo.ConsultarAsync(new(IdPais: 2, Activo: true), default),
            p => p.Codigo == 13781).Receta);
        Assert.Null(await catalogo.ObtenerAsync(gt.IdProducto, 2, default));

        await using var conexion = db.CreateConnection();
        await conexion.ExecuteAsync("INSERT finanzas.FacturaDetalle VALUES (@IdProducto)", sv);
        Assert.Equal(sv.IdProducto, await conexion.ExecuteScalarAsync<int>("SELECT idProducto FROM finanzas.FacturaDetalle"));
        await Assert.ThrowsAsync<SqlException>(() => conexion.ExecuteAsync("INSERT finanzas.FacturaDetalle VALUES (-1)"));
        Assert.IsType<BadRequestObjectResult>((await controlador.Importar(lote with { IdPais = 99 }, default)).Result);

        var cambio = new EscrituraCatalogoProducto(new("Nombre vigente", null, 13780, null, false, false, true, 2, false), 9);
        Assert.Null(await catalogo.ActualizarAsync(gt.IdProducto, cambio, default));
        Assert.Equal("Nombre vigente", (await catalogo.ActualizarAsync(sv.IdProducto, cambio, default))!.Nombre);
        Assert.Equal(0, (await catalogo.CambiarEstadoAsync(sv.IdProducto, new(0, 2, 9), default))!.Estado);
        Assert.Empty(await catalogo.ConsultarAsync(new(IdPais: 2, Activo: true, IdsProducto: [sv.IdProducto]), default));
        Assert.Equal(gt, await catalogo.ObtenerAsync(gt.IdProducto, 1, default));
    }

    private sealed class BasePrueba : IFinanceDbConnectionFactory, IAsyncDisposable
    {
        private const string Master = @"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=true;TrustServerCertificate=true;Pooling=false";
        private readonly string _nombre = $"BellConnectProductoPrueba_{Guid.NewGuid():N}";
        private bool _creada;

        public DbConnection CreateConnection() =>
            new SqlConnection(new SqlConnectionStringBuilder(Master) { InitialCatalog = _nombre }.ConnectionString);

        public async Task InicializarAsync()
        {
            await using var master = new SqlConnection(Master);
            await master.ExecuteAsync($"CREATE DATABASE [{_nombre}]");
            _creada = true;
            await using var conexion = CreateConnection();
            await conexion.ExecuteAsync("CREATE SCHEMA administracion");
            await conexion.ExecuteAsync("CREATE SCHEMA finanzas");
            await conexion.ExecuteAsync("""
                CREATE TABLE administracion.Pais (idPais int PRIMARY KEY);
                INSERT administracion.Pais VALUES (1),(2);
                CREATE TABLE administracion.Producto (
                    idProducto int IDENTITY PRIMARY KEY, nombre varchar(150) NOT NULL, nickName varchar(150),
                    codigo int NOT NULL, idUnidadBase int, creadoPor int, fechaCreado datetime NOT NULL,
                    modificadoPor int, fechaModificado datetime, manejaInventario bit NOT NULL, Receta bit NOT NULL,
                    esVendible bit NOT NULL, modificador bit NOT NULL, estado int NOT NULL,
                    idPais int NOT NULL REFERENCES administracion.Pais(idPais), UNIQUE(idPais,codigo)
                );
                CREATE TABLE finanzas.FacturaDetalle (idProducto int NOT NULL REFERENCES administracion.Producto(idProducto));
                """);
        }

        public async ValueTask DisposeAsync()
        {
            if (!_creada) return;
            await using var master = new SqlConnection(Master);
            await master.ExecuteAsync($"ALTER DATABASE [{_nombre}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_nombre}]");
        }
    }
}
