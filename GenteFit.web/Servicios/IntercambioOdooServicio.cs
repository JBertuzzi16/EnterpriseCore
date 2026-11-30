using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using GenteFit.Persistencia.Repositorios;
using GenteFit.Persistencia.Servicios;
using GenteFit.Persistencia.Xml;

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

// Configuración del intercambio con Odoo y generación de los lotes XML.
// La configuración se guarda en JSON junto a la del centro (C:\ProgramData\GenteFit por defecto)
// y los lotes se dejan en la carpeta de intercambio, de donde los recoge el módulo Python de Odoo.
public class IntercambioOdooServicio
{
    public const string NombreFichero = "configuracion-intercambio.json";
    public const string TipoActividades = "actividades";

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
    public string? RutaLote(string? fichero)
    {
        if (string.IsNullOrWhiteSpace(fichero) || fichero != Path.GetFileName(fichero) ||
            !fichero.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            return null;

        string ruta = Path.Combine(Obtener().CarpetaIntercambio, fichero);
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
