using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using GenteFit.Persistencia.Entidades;
using GenteFit.Persistencia.Repositorios;
using GenteFit.Persistencia.Servicios;
using GenteFit.Persistencia.Xml;
using Microsoft.EntityFrameworkCore;

namespace GenteFit.Web.Servicios;

// Parámetros del intercambio de datos con Odoo que el administrador puede cambiar.
// Los opcionales son "string?" para que ASP.NET Core no los marque como obligatorios.
public class ConfiguracionIntercambio
{
    [Required(ErrorMessage = "Indica la carpeta de intercambio.")]
    [StringLength(260)]
    [Display(Name = "Carpeta de intercambio")]
    public string CarpetaIntercambio { get; set; } = "";

    [Required(ErrorMessage = "Indica el prefijo de los lotes.")]
    [RegularExpression("^[A-Za-z0-9]{1,10}$", ErrorMessage = "El prefijo solo admite letras y números (máximo 10).")]
    [Display(Name = "Prefijo del lote")]
    public string PrefijoLote { get; set; } = "GF";

    [Range(1, 99999, ErrorMessage = "El número debe estar entre 1 y 99999.")]
    [Display(Name = "Siguiente número de lote")]
    public int SiguienteNumero { get; set; } = 1;

    // Se valida en IntercambioOdooServicio.Validar (puede quedar vacía).
    [StringLength(200)]
    [Display(Name = "Dirección del servidor Odoo")]
    public string? OdooUrl { get; set; } = "http://localhost:8069";

    [StringLength(100)]
    [Display(Name = "Base de datos de Odoo")]
    public string? OdooBaseDatos { get; set; } = "gentefit";

    [StringLength(100)]
    [Display(Name = "Usuario de Odoo")]
    public string? OdooUsuario { get; set; } = "admin";

    [RegularExpression(@"^[a-z][a-z0-9_]*(\.[a-z0-9_]+)+$", ErrorMessage = "El modelo de Odoo tiene la forma modulo.modelo (por ejemplo, gentefit.actividad).")]
    [StringLength(100)]
    [Display(Name = "Modelo de Odoo")]
    public string? OdooModelo { get; set; } = "gentefit.actividad";
}

// Un fichero de lote que ya está en la carpeta de intercambio.
public record LoteGenerado(string Fichero, string Codigo, DateTime Fecha, int Registros, string? Descripcion, long Bytes);

// Resultado de generar un lote nuevo.
public record ResultadoLote(string Codigo, string Ruta, int Registros);

// Un fichero que Odoo ha dejado en la carpeta de recibidos (intercambio inverso).
public record FicheroRecibido(string Fichero, DateTime Fecha, long Bytes);

// Resultado de importar en GenteFit un XML exportado desde Odoo.
public class ResultadoImportacionOdoo
{
    public string Fichero { get; set; } = "";
    public int Leidas { get; set; }
    public List<string> Actualizadas { get; } = new();
    public int SinCambios { get; set; }
    public List<string> Omitidas { get; } = new();
    public List<string> Avisos { get; } = new();
    public string? Error { get; set; }
    public string? MovidoA { get; set; }
    public bool HayError => Error != null;
}

// Configuración del intercambio con Odoo, generación de los lotes XML e importación de lo que devuelve Odoo.
// La configuración se guarda en JSON junto a la del centro (C:\ProgramData\GenteFit por defecto).
// Los lotes se dejan en la carpeta de intercambio, de donde los carga el módulo de Odoo (importador.py),
// y lo que exporta Odoo (exportador.py) se deja en la subcarpeta "recibidos" para cargarlo en GenteFit.
public class IntercambioOdooServicio
{
    public const string NombreFichero = "configuracion-intercambio.json";
    public const string TipoActividades = "actividades";
    public const string SubcarpetaRecibidos = "recibidos";
    public const string SubcarpetaProcesados = "procesados";

    private static readonly JsonSerializerOptions OpcionesJson = new() { WriteIndented = true };

    private readonly object _bloqueo = new();
    private readonly string _carpetaDatos;
    private readonly ILogger<IntercambioOdooServicio> _log;
    private ConfiguracionIntercambio? _cache;

    public string RutaFichero { get; }

    public IntercambioOdooServicio(IConfiguration configuracion, ILogger<IntercambioOdooServicio> log)
        : this(CarpetaDatosPorDefecto(configuracion), log)
    {
    }

    // Constructor para las pruebas: permite usar una carpeta temporal.
    public IntercambioOdooServicio(string carpetaDatos, ILogger<IntercambioOdooServicio> log)
    {
        _carpetaDatos = carpetaDatos;
        _log = log;
        RutaFichero = Path.Combine(carpetaDatos, NombreFichero);
    }

    // Carpeta que se propone si aún no hay ninguna configurada.
    public string CarpetaIntercambioPorDefecto => Path.Combine(_carpetaDatos, "intercambio");

    public ConfiguracionIntercambio Obtener()
    {
        lock (_bloqueo)
        {
            return Copiar(_cache ??= Leer());
        }
    }

    public void Guardar(ConfiguracionIntercambio configuracion)
    {
        Validar(configuracion);

        lock (_bloqueo)
        {
            Escribir(configuracion);
        }
    }

    // Código que tendrá el próximo lote, por ejemplo GF-2026-001.
    public static string CodigoLote(string prefijo, int numero, DateTime fecha) =>
        $"{prefijo.Trim().ToUpperInvariant()}-{fecha.Year}-{numero.ToString("000", CultureInfo.InvariantCulture)}";

    public static string NombreFicheroLote(string codigo) => $"{codigo}_{TipoActividades}.xml";

    public string SiguienteCodigo(DateTime fecha)
    {
        ConfiguracionIntercambio c = Obtener();
        return CodigoLote(c.PrefijoLote, c.SiguienteNumero, fecha);
    }

    // Exporta las actividades de la base de datos a un lote nuevo en la carpeta de intercambio.
    // Si ya existe un fichero con ese código (por ejemplo, tras restaurar una copia), se salta al siguiente número.
    public ResultadoLote GenerarLote(ActividadRepositorio actividades, string? descripcion, DateTime fecha)
    {
        ArgumentNullException.ThrowIfNull(actividades);

        lock (_bloqueo)
        {
            ConfiguracionIntercambio c = Copiar(_cache ??= Leer());
            Validar(c);

            Directory.CreateDirectory(c.CarpetaIntercambio);

            int numero = c.SiguienteNumero;
            string codigo, ruta;
            do
            {
                codigo = CodigoLote(c.PrefijoLote, numero, fecha);
                ruta = Path.Combine(c.CarpetaIntercambio, NombreFicheroLote(codigo));
                numero++;
            }
            while (File.Exists(ruta));

            var lote = new LoteIntercambio
            {
                Codigo = codigo,
                Descripcion = string.IsNullOrWhiteSpace(descripcion) ? null : descripcion.Trim(),
                Fecha = fecha,
                Tipo = TipoActividades,
                ModeloOdoo = c.OdooModelo
            };

            int registros = new ActividadExportacionXmlServicio(actividades).Exportar(ruta, lote);

            // El número solo avanza si el fichero se ha escrito bien.
            c.SiguienteNumero = numero;
            Escribir(c);

            _log.LogInformation("Lote {Codigo} generado en {Ruta} con {Registros} actividades.", codigo, ruta, registros);
            return new ResultadoLote(codigo, ruta, registros);
        }
    }

    // Lotes que hay en la carpeta de intercambio, del más reciente al más antiguo.
    // Los ficheros que no son lotes de GenteFit se ignoran.
    public List<LoteGenerado> ListarLotes()
    {
        string carpeta = Obtener().CarpetaIntercambio;
        var lotes = new List<LoteGenerado>();

        if (string.IsNullOrWhiteSpace(carpeta) || !Directory.Exists(carpeta))
            return lotes;

        try
        {
            foreach (string ruta in Directory.EnumerateFiles(carpeta, "*.xml"))
            {
                LoteIntercambio? lote = LoteIntercambio.Leer(ruta);
                if (lote == null)
                    continue;

                lotes.Add(new LoteGenerado(Path.GetFileName(ruta), lote.Codigo, lote.Fecha,
                    lote.Registros, lote.Descripcion, new FileInfo(ruta).Length));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "No se pudo leer la carpeta de intercambio {Carpeta}.", carpeta);
        }

        return lotes.OrderByDescending(l => l.Fecha).ThenByDescending(l => l.Codigo, StringComparer.Ordinal).ToList();
    }

    // Ruta completa de un lote de la carpeta de intercambio, o null si el nombre no es válido.
    // Solo se aceptan nombres de fichero sin carpetas, para que no se pueda leer nada fuera de la carpeta.
    public string? RutaLote(string? fichero) => RutaEnCarpeta(Obtener().CarpetaIntercambio, fichero);

    // ---------- Intercambio inverso: de Odoo a GenteFit ----------

    // Carpeta donde el módulo de Odoo deja sus XML (exportador.py) para que GenteFit los cargue.
    public string CarpetaRecibidos() => Path.Combine(Obtener().CarpetaIntercambio, SubcarpetaRecibidos);

    // Ficheros pendientes de importar, del más reciente al más antiguo.
    public List<FicheroRecibido> ListarRecibidos()
    {
        string carpeta = CarpetaRecibidos();
        var recibidos = new List<FicheroRecibido>();

        if (!Directory.Exists(carpeta))
            return recibidos;

        try
        {
            foreach (string ruta in Directory.EnumerateFiles(carpeta, "*.xml"))
            {
                var info = new FileInfo(ruta);
                recibidos.Add(new FicheroRecibido(info.Name, info.LastWriteTime, info.Length));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "No se pudo leer la carpeta de recibidos {Carpeta}.", carpeta);
        }

        return recibidos.OrderByDescending(f => f.Fecha).ToList();
    }

    // Carga en GenteFit un XML exportado desde Odoo. Cada actividad se busca por su ID de GenteFit
    // (atributo id), igual que hace el importador de Odoo con gentefit_id: si ha cambiado algo
    // se actualiza, si no existe en GenteFit se omite. Al terminar, el fichero pasa a "procesados"
    // para que no se vuelva a importar. Si el XML no se puede leer, no se toca nada.
    public ResultadoImportacionOdoo ImportarRecibido(ActividadRepositorio actividades, string? fichero, DateTime fecha)
    {
        ArgumentNullException.ThrowIfNull(actividades);
        var resultado = new ResultadoImportacionOdoo { Fichero = fichero ?? "" };

        string? ruta = RutaEnCarpeta(CarpetaRecibidos(), fichero);
        if (ruta == null)
        {
            resultado.Error = "El fichero no está en la carpeta de recibidos.";
            return resultado;
        }

        ResultadoLecturaXml<Actividad> lectura = new ActividadXmlLector().Leer(ruta);
        resultado.Avisos.AddRange(lectura.Avisos);
        resultado.Leidas = lectura.Elementos.Count;

        if (lectura.HayError)
        {
            resultado.Error = lectura.Error;
            return resultado;
        }

        var vistos = new HashSet<int>();
        foreach (Actividad recibida in lectura.Elementos)
            Aplicar(actividades, recibida, vistos, resultado);

        resultado.MovidoA = MoverAProcesados(ruta, fecha, resultado);
        _log.LogInformation("Importado {Fichero} desde Odoo: {Actualizadas} actualizadas, {SinCambios} sin cambios, {Omitidas} omitidas.",
            resultado.Fichero, resultado.Actualizadas.Count, resultado.SinCambios, resultado.Omitidas.Count);
        return resultado;
    }

    private static void Aplicar(ActividadRepositorio actividades, Actividad recibida, HashSet<int> vistos, ResultadoImportacionOdoo resultado)
    {
        string nombre = recibida.Nombre.Trim();

        if (recibida.Id <= 0)
        {
            resultado.Omitidas.Add($"{nombre} (no lleva el ID de GenteFit)");
            return;
        }

        if (!vistos.Add(recibida.Id))
        {
            resultado.Omitidas.Add($"{nombre} (el ID {recibida.Id} está repetido en el fichero)");
            return;
        }

        Actividad? actual = actividades.ObtenerPorId(recibida.Id);
        if (actual == null)
        {
            resultado.Omitidas.Add($"{nombre} (el ID {recibida.Id} no existe en GenteFit)");
            return;
        }

        // Si Odoo no manda descripción, se conserva la de GenteFit (es obligatoria).
        string descripcion = string.IsNullOrWhiteSpace(recibida.Descripcion) ? actual.Descripcion : recibida.Descripcion.Trim();

        bool cambianDatos = actual.Nombre != nombre || actual.Descripcion != descripcion ||
                            actual.DuracionMinutos != recibida.DuracionMinutos || actual.Intensidad != recibida.Intensidad;
        bool cambiaEstado = actual.Activa != recibida.Activa;

        if (!cambianDatos && !cambiaEstado)
        {
            resultado.SinCambios++;
            return;
        }

        try
        {
            if (cambianDatos)
                actividades.Actualizar(recibida.Id, nombre, descripcion, recibida.DuracionMinutos, recibida.Intensidad);

            if (cambiaEstado)
            {
                if (recibida.Activa) actividades.Activar(recibida.Id);
                else actividades.Desactivar(recibida.Id);
            }

            resultado.Actualizadas.Add(nombre);
        }
        catch (ArgumentException ex)
        {
            resultado.Omitidas.Add($"{nombre} ({ex.Message})");
        }
        catch (DbUpdateException)
        {
            resultado.Omitidas.Add($"{nombre} (no se ha podido guardar)");
        }
    }

    private string? MoverAProcesados(string ruta, DateTime fecha, ResultadoImportacionOdoo resultado)
    {
        try
        {
            string carpeta = Path.Combine(Path.GetDirectoryName(ruta)!, SubcarpetaProcesados);
            Directory.CreateDirectory(carpeta);
            string destino = Path.Combine(carpeta,
                $"{Path.GetFileNameWithoutExtension(ruta)}_{fecha.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.xml");
            File.Move(ruta, destino, overwrite: true);
            return destino;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "No se pudo mover {Ruta} a procesados.", ruta);
            resultado.Avisos.Add("Se ha importado, pero el fichero no se ha podido mover a «procesados»: bórralo o muévelo a mano para no importarlo dos veces.");
            return null;
        }
    }

    // Ruta completa de un fichero dentro de una carpeta, o null si el nombre no es válido o no existe.
    // Solo se aceptan nombres de fichero sin carpetas, para que no se pueda leer nada fuera de la carpeta.
    private static string? RutaEnCarpeta(string carpeta, string? fichero)
    {
        if (string.IsNullOrWhiteSpace(fichero) || fichero != Path.GetFileName(fichero) ||
            !fichero.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            return null;

        string ruta = Path.Combine(carpeta, fichero);
        return File.Exists(ruta) ? ruta : null;
    }

    public static void Validar(ConfiguracionIntercambio c)
    {
        var errores = new List<ValidationResult>();
        if (!Validator.TryValidateObject(c, new ValidationContext(c), errores, validateAllProperties: true))
            throw new ArgumentException(errores[0].ErrorMessage);

        if (!Path.IsPathFullyQualified(c.CarpetaIntercambio.Trim()))
            throw new ArgumentException("La carpeta de intercambio debe ser una ruta completa, por ejemplo C:\\GenteFit\\intercambio.");

        if (!string.IsNullOrWhiteSpace(c.OdooUrl) &&
            !(Uri.TryCreate(c.OdooUrl, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)))
            throw new ArgumentException("La dirección de Odoo debe empezar por http:// o https://.");
    }

    private void Escribir(ConfiguracionIntercambio configuracion)
    {
        configuracion.CarpetaIntercambio = configuracion.CarpetaIntercambio.Trim().Trim('"');
        configuracion.PrefijoLote = configuracion.PrefijoLote.Trim().ToUpperInvariant();

        Directory.CreateDirectory(Path.GetDirectoryName(RutaFichero)!);

        // Se escribe en un fichero temporal y luego se sustituye, para no dejarlo a medias.
        string temporal = RutaFichero + ".tmp";
        File.WriteAllText(temporal, JsonSerializer.Serialize(configuracion, OpcionesJson));
        File.Move(temporal, RutaFichero, overwrite: true);

        _cache = Copiar(configuracion);
    }

    private ConfiguracionIntercambio Leer()
    {
        ConfiguracionIntercambio? leida = null;
        try
        {
            if (File.Exists(RutaFichero))
                leida = JsonSerializer.Deserialize<ConfiguracionIntercambio>(File.ReadAllText(RutaFichero));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "No se pudo leer {Ruta}; se usan los valores por defecto.", RutaFichero);
        }

        leida ??= new ConfiguracionIntercambio();
        if (string.IsNullOrWhiteSpace(leida.CarpetaIntercambio))
            leida.CarpetaIntercambio = CarpetaIntercambioPorDefecto;
        return leida;
    }

    private static ConfiguracionIntercambio Copiar(ConfiguracionIntercambio origen) =>
        JsonSerializer.Deserialize<ConfiguracionIntercambio>(JsonSerializer.Serialize(origen))!;

    private static string CarpetaDatosPorDefecto(IConfiguration configuracion) =>
        configuracion["GenteFit:CarpetaDatos"] is { Length: > 0 } carpeta
            ? Environment.ExpandEnvironmentVariables(carpeta)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GenteFit");
}
