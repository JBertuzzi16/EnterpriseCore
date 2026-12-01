from .lector_xml import leer_actividades


def importar_actividades(env, archivo):
    filas = leer_actividades(archivo)
    actividades = env["gentefit.actividad"].with_context(active_test=False)
    resumen = {"creadas": 0, "actualizadas": 0, "sin_cambios": 0}

    with env.cr.savepoint():
        for datos in filas:
            # Buscamos por el ID de GenteFit, porque el nombre puede repetirse.
            registro = actividades.search(
                [("gentefit_id", "=", datos["gentefit_id"])], limit=1
            )

            if not registro:
                actividades.create(datos)
                resumen["creadas"] += 1
                continue

            cambios = {}
            for campo, nuevo in datos.items():
                if campo == "gentefit_id":
                    continue

                actual = registro[campo]
                if campo == "descripcion":
                    actual = actual or ""

                if actual != nuevo:
                    cambios[campo] = nuevo

            if cambios:
                registro.write(cambios)
                resumen["actualizadas"] += 1
            else:
                resumen["sin_cambios"] += 1

    return resumen
