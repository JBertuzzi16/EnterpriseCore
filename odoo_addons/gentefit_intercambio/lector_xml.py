"""Lee el XML de actividades de GenteFit y prepara los campos que usará Odoo."""

import sys
from xml.etree import ElementTree as ET


def _entero_positivo(texto, campo):
    try:
        numero = int(texto)
    except (TypeError, ValueError):
        raise ValueError(f"{campo}: se esperaba un número entero.") from None
    if not 1 <= numero <= 2_147_483_647:
        raise ValueError(f"{campo}: valor fuera del rango positivo de GenteFit.")
    return numero


def leer_actividades(archivo):
    """Acepta una ruta o un archivo abierto y devuelve un diccionario por actividad."""
    raiz = ET.parse(archivo).getroot()
    grupo = raiz.find("actividades")
    if raiz.tag != "gentefit" or grupo is None:
        raise ValueError("Se esperaba <actividades> dentro de <gentefit>.")

    actividades = []
    ids_leidos = set()
    for nodo in grupo.findall("actividad"):
        gentefit_id = _entero_positivo(nodo.get("id"), "ID de actividad")
        if gentefit_id in ids_leidos:
            raise ValueError(f"El ID {gentefit_id} está repetido en el XML.")
        ids_leidos.add(gentefit_id)

        nombre = nodo.findtext("nombre", "").strip()
        intensidad = nodo.findtext("intensidad", "").strip().upper()
        activa = nodo.findtext("activa", "").strip().lower()
        if not nombre:
            raise ValueError(f"Actividad {gentefit_id}: falta el nombre.")
        if intensidad not in ("BAJA", "MEDIA", "ALTA"):
            raise ValueError(f"Actividad {gentefit_id}: intensidad desconocida.")
        if activa not in ("true", "false", "1", "0"):
            raise ValueError(f"Actividad {gentefit_id}: valor de 'activa' no válido.")

        actividades.append({
            "gentefit_id": gentefit_id,
            "name": nombre,
            "descripcion": nodo.findtext("descripcion", ""),
            "intensidad": intensidad,
            "duracion_minutos": _entero_positivo(
                nodo.findtext("duracion"), f"Duración de la actividad {gentefit_id}"
            ),
            "active": activa in ("true", "1"),
        })
    return actividades


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("Uso: python lector_xml.py <archivo.xml>")
    try:
        actividades = leer_actividades(sys.argv[1])
    except (OSError, ET.ParseError, ValueError) as error:
        raise SystemExit(f"No se pudo leer el XML: {error}") from None
    print(f"Actividades leídas: {len(actividades)}")
    if actividades:
        primera = actividades[0]
        print(f"Primera: {primera['name']} | ID GenteFit: {primera['gentefit_id']} | "
              f"{primera['duracion_minutos']} min")
