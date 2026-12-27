# Brisa

Limpieza, privacidad y personalización para Windows en un solo archivo. Sin anuncios, sin cuentas, sin suscripciones y sin telemetría.

![Pantalla de inicio de Brisa](docs/inicio.png)

> **Versión de prueba.** Brisa borra archivos y cambia ajustes de Windows. Antes de usarla por primera vez, [crea un punto de restauración](#antes-de-empezar).

## Descargar

1. Entra en [la última versión](https://github.com/deverik159/brisa/releases/latest) y descarga `Brisa.exe`.
2. Comprueba [la huella del archivo](#comprobar-la-huella).
3. Ábrelo desde el Explorador de archivos. No se instala.

Funciona en Windows 10 (1903 o posterior) y Windows 11 de 64 bits.

**Aviso de Windows.** La primera vez puede aparecer «Windows protegió su PC», porque Brisa no tiene una firma digital de pago. Si la huella coincide, pulsa **Más información** y **Ejecutar de todas formas**. Si no coincide, no lo abras.

### Comprobar la huella

La huella confirma que tu archivo es idéntico al publicado. Abre PowerShell en la carpeta de la descarga y escribe:

```powershell
Get-FileHash .\Brisa.exe -Algorithm SHA256
```

El resultado debe ser igual al que aparece en la página de la versión que descargaste. Da igual si las letras salen en mayúsculas o minúsculas.

### Recibir versiones nuevas

Brisa no se actualiza sola. Pulsa **Buscar nueva**, abajo a la izquierda: si hay una versión nueva, abre la página de descarga. Cierra Brisa y sustituye el archivo anterior; tus ajustes y copias se conservan.

En GitHub también puedes pulsar **Watch → Custom → Releases** para que te avise por correo.

## Qué hace

### Lanzador

Los programas del menú Inicio, para abrirlos con un clic o escribiendo su nombre. Están separados en **Juegos**, **Programas**, **Herramientas** y **Windows**, y puedes ver solo una categoría. Puedes fijar tus favoritos arriba. No muestra desinstaladores, manuales ni enlaces web.

Brisa deduce la categoría por la carpeta y el tipo de acceso de cada programa, y por los juegos que Windows ya reconoce. Las herramientas las reconoce por el nombre, así que puede equivocarse: con clic derecho sobre un programa lo mueves a otra categoría y Brisa lo recuerda.

![Lanzador de programas](docs/lanzador.png)

### Limpieza

Busca archivos temporales, cachés de gráficos, navegadores y aplicaciones, informes de error y descargas de Windows Update. Muestra cuánto ocupa cada cosa y borra solo lo que marques, después de confirmarlo.

- **Lo que limpia se borra de forma permanente**, sin pasar por la papelera.
- No borra documentos, contraseñas, historial ni sesiones de los navegadores.
- Se salta los archivos en uso y los navegadores abiertos.
- La papelera de reciclaje viene sin marcar.

### Privacidad

Interruptores para el identificador de publicidad, las sugerencias, los datos de diagnóstico, el historial de actividad, Recall, Bing en Inicio y otros. Brisa guarda el valor que tenías antes de cambiarlo, para poder deshacerlo.

Windows Home y Pro siempre envían un mínimo de datos obligatorios. Brisa lo reduce, pero no puede llevarlo a cero. No toca Windows Update ni Defender.

### Programas

- **Desinstalar:** abre el desinstalador de cada programa y después busca lo que dejó. Puedes revisarlo carpeta por carpeta y archivo por archivo. Los restos van a la papelera.
- **Actualizaciones:** compara tus versiones con las de [winget](https://learn.microsoft.com/windows/package-manager/winget/), el gestor de programas de Microsoft, y actualiza las que elijas. Al hacerlo, winget acepta en tu nombre la licencia de cada programa.

### Personalizar

Fondos de escritorio, cursores, iconos de Windows, carpetas y accesos directos, modo oscuro y transparencias. Puedes usar los packs incluidos o los tuyos. Cada apartado tiene **Volver al original**. Si algún icono antiguo no cambia, pulsa **Reiniciar Explorador**: cierra las carpetas abiertas y la barra de tareas vuelve en unos segundos.

![Sección Personalizar](docs/personalizar.png)

### Tienda

Cursores, iconos y fondos gratuitos, con licencia abierta, que se instalan con un clic. Lo que instales aparece también en Personalizar, y **Volver al original** lo deshace.

![Tienda de Brisa](docs/tienda.png)

- **Cursores e iconos:** una lista corta y revisada. Brisa los descarga de la página de cada autor y comprueba su huella; si un archivo cambió, no lo instala.
- **Fondos:** fotos destacadas de [Wikimedia Commons](https://commons.wikimedia.org/). Sus colaboradores pueden cambiarlas, así que no tienen huella fija.
- Solo guarda imágenes y cursores. Nunca extrae ni ejecuta programas o scripts de un pack.
- Cada elemento muestra su autor y su licencia. Para usarlo fuera de tu escritorio, revisa antes qué permite.

### Teclado

Detecta el teclado AULA MINI 60 HE PRO conectado por cable y abre AULA HUB, la web oficial para configurarlo. Con otros teclados no hace nada.

## Qué no hace

- No recopila ni envía datos tuyos, y no guarda registros de lo que haces.
- No limpia el registro de Windows: apenas libera espacio y puede dañar programas.
- No borra, actualiza ni cambia nada sin que lo pidas.

**Cuándo usa internet:** al buscar o instalar actualizaciones de programas (winget), al pulsar **Buscar nueva** (GitHub), al abrir AULA HUB (web de AULA) y en la Tienda, al ver fotos (Wikimedia) o instalar algo (GitHub o Wikimedia). En ningún otro momento.

**Qué guarda en tu equipo:** los valores originales, los fondos, cursores e iconos que uses y tus preferencias, en `%LOCALAPPDATA%\Brisa`. No borres esa carpeta mientras quieras poder deshacer los cambios.

## Antes de empezar

1. Busca **Crear un punto de restauración** en el menú Inicio y pulsa **Crear…**. Un punto de restauración recupera ajustes de Windows, no archivos borrados.
2. Empieza por algo pequeño: analiza, revisa la lista y limpia solo una categoría.
3. Usa **Abrir como admin.** solo cuando lo necesites. Hace falta para las zonas del sistema y para cambios en todo el equipo.

En un equipo del trabajo o de la escuela, pregunta antes a quien lo administra.

**Para dejar de usarla:** deshaz los cambios que no quieras conservar, borra `Brisa.exe` y después la carpeta `%LOCALAPPDATA%\Brisa`.

## Compilarla tú

No hace falta instalar nada: usa el compilador que ya trae Windows. Descarga el código y ejecuta `compilar.cmd`; crea `Brisa.exe` en la misma carpeta. La huella de tu copia será distinta de la publicada, porque el compilador incluye la fecha en el archivo.

| Archivo | Contenido |
| --- | --- |
| `src/Cleaner.cs` | Qué se limpia y las protecciones para no borrar de más |
| `src/Privacy.cs` | Ajustes de privacidad y copia de los valores originales |
| `src/Programs.cs`, `src/Leftovers.cs`, `src/Winget.cs` | Desinstalar, buscar restos y actualizar |
| `src/Personalize.cs`, `src/ShellFiles.cs`, `src/Art.cs` | Fondos, cursores e iconos |
| `src/ExplorerRestart.cs` | Reinicio ordenado del Explorador de Windows |
| `src/Store.cs`, `src/tienda.txt` | Tienda: descarga segura y catálogo con huellas |
| `src/Release.cs` | Aviso de versiones nuevas de Brisa |
| `src/Launcher.cs` | Lista de programas para abrirlos |
| `src/Keyboard.cs` | Detección del teclado AULA |
| `tests/Tests.cs` | Pruebas con carpetas y ajustes falsos |

## Créditos de la Tienda

Los packs pertenecen a sus autores y no se incluyen en Brisa, salvo las miniaturas de `src/tienda.png`, que conservan la licencia de cada obra:

- Cursores [Bibata](https://github.com/ful1e5/Bibata_Cursor), [BreezeX](https://github.com/ful1e5/BreezeX_Cursor), [Fuchsia](https://github.com/ful1e5/fuchsia-cursor) y [GoogleDot](https://github.com/ful1e5/Google_Cursor), de ful1e5. GPL-3.0.
- Iconos [Oxygen](https://github.com/KDE/oxygen-icons), de KDE. LGPL-3.0.
- Iconos [Fluent Emoji](https://github.com/microsoft/fluentui-emoji), de Microsoft. MIT.
- Carpetas de [sameerasw](https://github.com/sameerasw/folder-icons). CC0.

Brisa no tiene relación con estos autores ni con sus marcas.
