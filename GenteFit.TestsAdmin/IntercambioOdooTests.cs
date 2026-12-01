using System.Xml.Linq;
using GenteFit.Persistencia.Entidades;
using GenteFit.Persistencia.Repositorios;
using GenteFit.Persistencia.Xml;
using GenteFit.Web.Servicios;
using Microsoft.Extensions.Logging.Abstractions;

namespace GenteFit.TestsAdmin;

// Datos del lote dentro del XML de intercambio (sin base de datos).
public class LoteIntercambioTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "GenteFitLote_" + Guid.NewGuid().ToString("N"));

    private static List<Actividad> Actividades() => new()
    {
        new Actividad { Id = 1, Nombre = "Spinning", Descripcion = "Ciclo indoor", Intensidad = NivelIntensidad.ALTA, DuracionMinutos = 45 },
        new Actividad { Id = 2, Nombre = "Yoga", Descripcion = "Estiramientos", Intensidad = NivelIntensidad.BAJA, DuracionMinutos = 60 }
    };

    private static LoteIntercambio Lote() => new()
    {
        Codigo = "GF-2026-001",
        Descripcion = "Catálogo de diciembre",
        Fecha = new DateTime(2026, 12, 1, 10, 30, 0),
        ModeloOdoo = "gentefit.actividad"
    };

    [Fact]
    public void Exportar_ConLote_EscribeLosDatosEnLaEtiquetaRaiz()
    {
        string ruta = Path.Combine(_carpeta, "lote.xml");

        ActividadXmlExportador.Exportar(Actividades(), ruta, Lote());

        XElement raiz = XDocument.Load(ruta).Root!;
        Assert.Equal("gentefit", raiz.Name.LocalName);
        Assert.Equal("1.0", (string?)raiz.Attribute("version"));
        Assert.Equal("GF-2026-001", (string?)raiz.Attribute("lote"));
        Assert.Equal("2026-12-01T10:30:00", (string?)raiz.Attribute("fecha"));
        Assert.Equal("GenteFit", (string?)raiz.Attribute("origen"));
        Assert.Equal("Odoo", (string?)raiz.Attribute("destino"));
        Assert.Equal("actividades", (string?)raiz.Attribute("tipo"));
        Assert.Equal("gentefit.actividad", (string?)raiz.Attribute("modelo"));
        Assert.Equal("2", (string?)raiz.Attribute("registros"));
        Assert.Equal("Catálogo de diciembre", (string?)raiz.Attribute("descripcion"));
    }

    [Fact]
    public void Exportar_SinLote_MantieneElFormatoAnterior()
    {
        string ruta = Path.Combine(_carpeta, "sin-lote.xml");

        ActividadXmlExportador.Exportar(Actividades(), ruta);

        XElement raiz = XDocument.Load(ruta).Root!;
        Assert.Null(raiz.Attribute("lote"));
        Assert.Equal(2, raiz.Descendants("actividad").Count());
    }

    [Fact]
    public void Leer_DevuelveLosDatosDelLote()
    {
        string ruta = Path.Combine(_carpeta, "lote.xml");
        ActividadXmlExportador.Exportar(Actividades(), ruta, Lote());

        LoteIntercambio? lote = LoteIntercambio.Leer(ruta);

        Assert.NotNull(lote);
        Assert.Equal("GF-2026-001", lote.Codigo);
        Assert.Equal(new DateTime(2026, 12, 1, 10, 30, 0), lote.Fecha);
        Assert.Equal(2, lote.Registros);
        Assert.Equal("gentefit.actividad", lote.ModeloOdoo);
    }

    [Fact]
    public void Leer_FicheroSinLoteOMalFormado_DevuelveNull()
    {
        string sinLote = Path.Combine(_carpeta, "sin-lote.xml");
        ActividadXmlExportador.Exportar(Actividades(), sinLote);
        string roto = Path.Combine(_carpeta, "roto.xml");
        File.WriteAllText(roto, "<gentefit lote=\"X\"");

        Assert.Null(LoteIntercambio.Leer(sinLote));
        Assert.Null(LoteIntercambio.Leer(roto));
        Assert.Null(LoteIntercambio.Leer(Path.Combine(_carpeta, "no-existe.xml")));
    }

    [Fact]
    public void LectorDeActividades_LeeUnLoteSinAvisos()
    {
        string ruta = Path.Combine(_carpeta, "lote.xml");
        ActividadXmlExportador.Exportar(Actividades(), ruta, Lote());

        var lectura = new ActividadXmlLector().Leer(ruta);

        Assert.False(lectura.HayError);
        Assert.Empty(lectura.Avisos);
        Assert.Equal(new[] { 1, 2 }, lectura.Elementos.Select(a => a.Id));
        Assert.Equal(new[] { "Spinning", "Yoga" }, lectura.Elementos.Select(a => a.Nombre));
    }

    [Fact]
    public void Exportar_LoteSinCodigo_SeRechaza()
    {
        var lote = new LoteIntercambio { Codigo = " " };

        Assert.Throws<ArgumentException>(() =>
            ActividadXmlExportador.Exportar(Actividades(), Path.Combine(_carpeta, "x.xml"), lote));
    }

    public void Dispose()
    {
        if (Directory.Exists(_carpeta))
            Directory.Delete(_carpeta, recursive: true);
        GC.SuppressFinalize(this);
    }
}

// Parámetros del intercambio guardados en fichero (carpeta temporal, sin base de datos).
public class IntercambioOdooConfiguracionTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "GenteFitIntercambio_" + Guid.NewGuid().ToString("N"));

    private IntercambioOdooServicio NuevoServicio() =>
        new(_carpeta, NullLogger<IntercambioOdooServicio>.Instance);

    [Fact]
    public void SinFichero_DevuelveValoresPorDefecto()
    {
        ConfiguracionIntercambio c = NuevoServicio().Obtener();

        Assert.Equal(Path.Combine(_carpeta, "intercambio"), c.CarpetaIntercambio);
        Assert.Equal("GF", c.PrefijoLote);
        Assert.Equal(1, c.SiguienteNumero);
        Assert.Equal("http://localhost:8069", c.OdooUrl);
        Assert.Equal("gentefit.actividad", c.OdooModelo);
    }

    [Fact]
    public void Guardar_SeConservaAlVolverAArrancar()
    {
        NuevoServicio().Guardar(new ConfiguracionIntercambio
        {
            CarpetaIntercambio = Path.Combine(_carpeta, "salida"),
            PrefijoLote = "bcn",
            SiguienteNumero = 7,
            OdooUrl = "https://odoo.gentefit.test",
            OdooBaseDatos = "produccion",
            OdooUsuario = "gestor",
            OdooModelo = "gentefit.clase"
        });

        ConfiguracionIntercambio c = NuevoServicio().Obtener();

        Assert.Equal(Path.Combine(_carpeta, "salida"), c.CarpetaIntercambio);
        Assert.Equal("BCN", c.PrefijoLote);
        Assert.Equal(7, c.SiguienteNumero);
        Assert.Equal("https://odoo.gentefit.test", c.OdooUrl);
        Assert.Equal("produccion", c.OdooBaseDatos);
        Assert.Equal("gentefit.clase", c.OdooModelo);
    }

    [Theory]
    [InlineData("GF-1", 1, "http://localhost:8069", "gentefit.actividad")]      // prefijo con guion
    [InlineData("GF", 0, "http://localhost:8069", "gentefit.actividad")]        // número fuera de rango
    [InlineData("GF", 1, "ftp://servidor", "gentefit.actividad")]              // dirección que no es http
    [InlineData("GF", 1, "http://localhost:8069", "Actividad")]               // modelo sin punto
    public void Guardar_DatosIncorrectos_SeRechazan(string prefijo, int numero, string url, string modelo)
    {
        var c = new ConfiguracionIntercambio
        {
            CarpetaIntercambio = Path.Combine(_carpeta, "salida"),
            PrefijoLote = prefijo,
            SiguienteNumero = numero,
            OdooUrl = url,
            OdooModelo = modelo
        };

        Assert.Throws<ArgumentException>(() => NuevoServicio().Guardar(c));
        Assert.False(File.Exists(NuevoServicio().RutaFichero));
    }

    [Fact]
    public void Guardar_CarpetaRelativa_SeRechaza()
    {
        var c = new ConfiguracionIntercambio { CarpetaIntercambio = "intercambio" };

        Assert.Throws<ArgumentException>(() => NuevoServicio().Guardar(c));
    }

    [Fact]
    public void CodigoLote_LlevaPrefijoAnioYNumero()
    {
        Assert.Equal("GF-2026-007", IntercambioOdooServicio.CodigoLote("gf", 7, new DateTime(2026, 12, 1)));
        Assert.Equal("BCN-2027-1234", IntercambioOdooServicio.CodigoLote("BCN", 1234, new DateTime(2027, 1, 5)));
    }

    [Theory]
    [InlineData(@"..\configuracion-intercambio.json")]
    [InlineData(@"..\otro.xml")]
    [InlineData("lote.txt")]
    [InlineData("")]
    public void RutaLote_NombresNoValidos_DevuelveNull(string fichero)
    {
        Assert.Null(NuevoServicio().RutaLote(fichero));
    }

    public void Dispose()
    {
        if (Directory.Exists(_carpeta))
            Directory.Delete(_carpeta, recursive: true);
        GC.SuppressFinalize(this);
    }
}

// Prueba de integración: base de datos SQL Server -> lote XML en la carpeta de intercambio -> lectura.
public class IntercambioOdooIntegracionTests : BaseDatosPrueba, IDisposable
{
    private static readonly DateTime Fecha = new(2026, 12, 1, 9, 0, 0);

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "GenteFitIntegracion_" + Guid.NewGuid().ToString("N"));
    private readonly IntercambioOdooServicio _servicio;

    public IntercambioOdooIntegracionTests()
    {
        Contexto.Actividades.AddRange(
            new Actividad { Nombre = "Pilates", Descripcion = "Suelo", Intensidad = NivelIntensidad.MEDIA, DuracionMinutos = 50 },
            new Actividad { Nombre = "Spinning", Descripcion = "Ciclo indoor", Intensidad = NivelIntensidad.ALTA, DuracionMinutos = 45 },
            new Actividad { Nombre = "Yoga", Descripcion = "Estiramientos", Intensidad = NivelIntensidad.BAJA, DuracionMinutos = 60, Activa = false });
        Contexto.SaveChanges();

        _servicio = new IntercambioOdooServicio(_carpeta, NullLogger<IntercambioOdooServicio>.Instance);
    }

    private ActividadRepositorio Repositorio() => new(ContextoNuevo());

    [Fact]
    public void GenerarLote_EscribeTodasLasActividadesEnLaCarpetaDeIntercambio()
    {
        ResultadoLote resultado = _servicio.GenerarLote(Repositorio(), "Primera carga", Fecha);

        string esperado = Path.Combine(_carpeta, "intercambio", "GF-2026-001_actividades.xml");
        Assert.Equal("GF-2026-001", resultado.Codigo);
        Assert.Equal(esperado, resultado.Ruta);
        Assert.Equal(3, resultado.Registros);
        Assert.True(File.Exists(esperado));

        var lectura = new ActividadXmlLector().Leer(esperado);
        Assert.False(lectura.HayError);
        Assert.Equal(new[] { "Pilates", "Spinning", "Yoga" }, lectura.Elementos.Select(a => a.Nombre).OrderBy(n => n));
        Assert.Equal(
            ContextoNuevo().Actividades.Select(a => a.Id).OrderBy(id => id).ToList(),
            lectura.Elementos.Select(a => a.Id).OrderBy(id => id).ToList());
        Assert.False(lectura.Elementos.Single(a => a.Nombre == "Yoga").Activa);
    }

    [Fact]
    public void GenerarLote_AvanzaElNumeroYLoGuarda()
    {
        _servicio.GenerarLote(Repositorio(), null, Fecha);
        ResultadoLote segundo = _servicio.GenerarLote(Repositorio(), null, Fecha);

        Assert.Equal("GF-2026-002", segundo.Codigo);

        // Otra instancia (como al reiniciar la aplicación) continúa por el 3.
        var reiniciado = new IntercambioOdooServicio(_carpeta, NullLogger<IntercambioOdooServicio>.Instance);
        Assert.Equal(3, reiniciado.Obtener().SiguienteNumero);
        Assert.Equal("GF-2026-003", reiniciado.SiguienteCodigo(Fecha));
    }

    [Fact]
    public void GenerarLote_NoSobrescribeUnFicheroQueYaExiste()
    {
        string carpeta = Path.Combine(_carpeta, "intercambio");
        Directory.CreateDirectory(carpeta);
        File.WriteAllText(Path.Combine(carpeta, "GF-2026-001_actividades.xml"), "<otro/>");

        ResultadoLote resultado = _servicio.GenerarLote(Repositorio(), null, Fecha);

        Assert.Equal("GF-2026-002", resultado.Codigo);
        Assert.Equal("<otro/>", File.ReadAllText(Path.Combine(carpeta, "GF-2026-001_actividades.xml")));
    }

    [Fact]
    public void ListarLotes_DevuelveLosLotesDelMasRecienteAlMasAntiguo()
    {
        _servicio.GenerarLote(Repositorio(), "Enero", new DateTime(2026, 1, 10));
        _servicio.GenerarLote(Repositorio(), "Febrero", new DateTime(2026, 2, 10));
        File.WriteAllText(Path.Combine(_carpeta, "intercambio", "notas.xml"), "<notas/>");

        List<LoteGenerado> lotes = _servicio.ListarLotes();

        Assert.Equal(new[] { "GF-2026-002", "GF-2026-001" }, lotes.Select(l => l.Codigo));
        Assert.Equal("Febrero", lotes[0].Descripcion);
        Assert.All(lotes, l => Assert.Equal(3, l.Registros));
        Assert.NotNull(_servicio.RutaLote(lotes[0].Fichero));
    }

    [Fact]
    public void GenerarLote_ConLosParametrosGuardados_UsaPrefijoYModelo()
    {
        _servicio.Guardar(new ConfiguracionIntercambio
        {
            CarpetaIntercambio = Path.Combine(_carpeta, "odoo"),
            PrefijoLote = "BCN",
            SiguienteNumero = 41,
            OdooModelo = "gentefit.clase"
        });

        ResultadoLote resultado = _servicio.GenerarLote(Repositorio(), null, Fecha);

        Assert.Equal("BCN-2026-041", resultado.Codigo);
        LoteIntercambio? lote = LoteIntercambio.Leer(resultado.Ruta);
        Assert.NotNull(lote);
        Assert.Equal("gentefit.clase", lote.ModeloOdoo);
        Assert.StartsWith(Path.Combine(_carpeta, "odoo"), resultado.Ruta);
    }

    // El lote cumple las reglas del lector del módulo de Odoo (odoo_addons/gentefit_intercambio/lector_xml.py):
    // raíz <gentefit> con <actividades>, id entero positivo y único, nombre, intensidad BAJA/MEDIA/ALTA,
    // duración entera positiva y activa true/false.
    [Fact]
    public void GenerarLote_CumpleElFormatoQueEsperaElModuloDeOdoo()
    {
        ResultadoLote resultado = _servicio.GenerarLote(Repositorio(), null, Fecha);

        XElement raiz = XDocument.Load(resultado.Ruta).Root!;
        Assert.Equal("gentefit", raiz.Name.LocalName);
        XElement grupo = raiz.Element("actividades")!;
        Assert.NotNull(grupo);

        var ids = new HashSet<int>();
        foreach (XElement a in grupo.Elements("actividad"))
        {
            Assert.True(int.TryParse((string?)a.Attribute("id"), out int id) && id > 0);
            Assert.True(ids.Add(id));
            Assert.False(string.IsNullOrWhiteSpace(a.Element("nombre")?.Value));
            Assert.Contains(a.Element("intensidad")?.Value, new[] { "BAJA", "MEDIA", "ALTA" });
            Assert.True(int.TryParse(a.Element("duracion")?.Value, out int duracion) && duracion > 0);
            Assert.Contains(a.Element("activa")?.Value, new[] { "true", "false" });
        }
        Assert.Equal(3, ids.Count);
    }

    public new void Dispose()
    {
        if (Directory.Exists(_carpeta))
            Directory.Delete(_carpeta, recursive: true);
        base.Dispose();
    }
}

// Intercambio inverso: XML exportado por Odoo (exportador.py) -> carpeta "recibidos" -> base de datos de GenteFit.
public class IntercambioDesdeOdooTests : BaseDatosPrueba, IDisposable
{
    private static readonly DateTime Fecha = new(2026, 12, 2, 12, 0, 0);

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "GenteFitDesdeOdoo_" + Guid.NewGuid().ToString("N"));
    private readonly IntercambioOdooServicio _servicio;
    private readonly Actividad _pilates;
    private readonly Actividad _spinning;

    public IntercambioDesdeOdooTests()
    {
        _pilates = new Actividad { Nombre = "Pilates", Descripcion = "Suelo", Intensidad = NivelIntensidad.MEDIA, DuracionMinutos = 50 };
        _spinning = new Actividad { Nombre = "Spinning", Descripcion = "Ciclo indoor", Intensidad = NivelIntensidad.ALTA, DuracionMinutos = 45 };
        Contexto.Actividades.AddRange(_pilates, _spinning);
        Contexto.SaveChanges();

        _servicio = new IntercambioOdooServicio(_carpeta, NullLogger<IntercambioOdooServicio>.Instance);
    }

    private ActividadRepositorio Repositorio() => new(ContextoNuevo());

    private string Recibidos => Path.Combine(_carpeta, "intercambio", "recibidos");

    // Escribe un fichero con el mismo formato que genera exportador.py en Odoo.
    private void DejarFicheroDeOdoo(string nombre, string actividades)
    {
        Directory.CreateDirectory(Recibidos);
        File.WriteAllText(Path.Combine(Recibidos, nombre),
            "<?xml version='1.0' encoding='utf-8'?>\n<gentefit version=\"1.0\">\n  <actividades>\n" + actividades + "  </actividades>\n</gentefit>");
    }

    private static string XmlActividad(int id, string nombre, string descripcion, string intensidad, int duracion, bool activa) =>
        $"    <actividad id=\"{id}\">\n      <nombre>{nombre}</nombre>\n      <descripcion>{descripcion}</descripcion>\n" +
        $"      <intensidad>{intensidad}</intensidad>\n      <duracion>{duracion}</duracion>\n      <activa>{(activa ? "true" : "false")}</activa>\n    </actividad>\n";

    [Fact]
    public void ImportarRecibido_ActualizaPorIdDeGenteFit()
    {
        DejarFicheroDeOdoo("actividades_odoo.xml",
            XmlActividad(_pilates.Id, "Pilates", "Suelo y core", "ALTA", 55, true) +
            XmlActividad(_spinning.Id, "Spinning", "Ciclo indoor", "ALTA", 45, true) +
            XmlActividad(9999, "Boxeo", "No está en GenteFit", "ALTA", 60, true));

        ResultadoImportacionOdoo r = _servicio.ImportarRecibido(Repositorio(), "actividades_odoo.xml", Fecha);

        Assert.False(r.HayError);
        Assert.Equal(3, r.Leidas);
        Assert.Equal(new[] { "Pilates" }, r.Actualizadas);
        Assert.Equal(1, r.SinCambios);
        Assert.Single(r.Omitidas, o => o.Contains("9999"));

        Actividad pilates = ContextoNuevo().Actividades.Single(a => a.Id == _pilates.Id);
        Assert.Equal(55, pilates.DuracionMinutos);
        Assert.Equal(NivelIntensidad.ALTA, pilates.Intensidad);
        Assert.Equal("Suelo y core", pilates.Descripcion);
        Assert.Equal(2, ContextoNuevo().Actividades.Count());
    }

    [Fact]
    public void ImportarRecibido_ActividadArchivadaEnOdoo_SeDesactiva()
    {
        DejarFicheroDeOdoo("archivada.xml", XmlActividad(_spinning.Id, "Spinning", "Ciclo indoor", "ALTA", 45, false));

        ResultadoImportacionOdoo r = _servicio.ImportarRecibido(Repositorio(), "archivada.xml", Fecha);

        Assert.Equal(new[] { "Spinning" }, r.Actualizadas);
        Assert.False(ContextoNuevo().Actividades.Single(a => a.Id == _spinning.Id).Activa);
    }

    [Fact]
    public void ImportarRecibido_SinDescripcion_ConservaLaDeGenteFit()
    {
        DejarFicheroDeOdoo("sin-descripcion.xml", XmlActividad(_pilates.Id, "Pilates", "", "MEDIA", 60, true));

        _servicio.ImportarRecibido(Repositorio(), "sin-descripcion.xml", Fecha);

        Actividad pilates = ContextoNuevo().Actividades.Single(a => a.Id == _pilates.Id);
        Assert.Equal("Suelo", pilates.Descripcion);
        Assert.Equal(60, pilates.DuracionMinutos);
    }

    [Fact]
    public void ImportarRecibido_MueveElFicheroAProcesados()
    {
        DejarFicheroDeOdoo("actividades_odoo.xml", XmlActividad(_pilates.Id, "Pilates", "Suelo", "MEDIA", 50, true));

        ResultadoImportacionOdoo r = _servicio.ImportarRecibido(Repositorio(), "actividades_odoo.xml", Fecha);

        Assert.Equal(Path.Combine(Recibidos, "procesados", "actividades_odoo_20261202-120000.xml"), r.MovidoA);
        Assert.True(File.Exists(r.MovidoA));
        Assert.Empty(_servicio.ListarRecibidos());
    }

    [Fact]
    public void ImportarRecibido_XmlMalFormado_NoTocaNadaNiMueveElFichero()
    {
        Directory.CreateDirectory(Recibidos);
        File.WriteAllText(Path.Combine(Recibidos, "roto.xml"), "<gentefit><actividades><actividad id=\"1\">");

        ResultadoImportacionOdoo r = _servicio.ImportarRecibido(Repositorio(), "roto.xml", Fecha);

        Assert.True(r.HayError);
        Assert.Null(r.MovidoA);
        Assert.True(File.Exists(Path.Combine(Recibidos, "roto.xml")));
        Assert.Equal(50, ContextoNuevo().Actividades.Single(a => a.Id == _pilates.Id).DuracionMinutos);
    }

    [Theory]
    [InlineData(@"..\configuracion-intercambio.json")]
    [InlineData(@"..\..\otro.xml")]
    [InlineData("no-existe.xml")]
    public void ImportarRecibido_FicheroFueraDeLaCarpeta_SeRechaza(string fichero)
    {
        ResultadoImportacionOdoo r = _servicio.ImportarRecibido(Repositorio(), fichero, Fecha);

        Assert.True(r.HayError);
    }

    // Ida y vuelta: GenteFit genera un lote, Odoo lo devuelve igual y al importarlo no cambia nada.
    [Fact]
    public void CicloCompleto_LoteDevueltoSinCambios_NoModificaNada()
    {
        ResultadoLote lote = _servicio.GenerarLote(Repositorio(), "Ida", Fecha);
        Directory.CreateDirectory(Recibidos);
        File.Copy(lote.Ruta, Path.Combine(Recibidos, "vuelta.xml"));

        ResultadoImportacionOdoo r = _servicio.ImportarRecibido(Repositorio(), "vuelta.xml", Fecha);

        Assert.False(r.HayError);
        Assert.Empty(r.Actualizadas);
        Assert.Empty(r.Omitidas);
        Assert.Equal(2, r.SinCambios);
    }

    public new void Dispose()
    {
        if (Directory.Exists(_carpeta))
            Directory.Delete(_carpeta, recursive: true);
        base.Dispose();
    }
}
