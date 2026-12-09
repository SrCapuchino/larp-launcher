# Larp Launcher

Lanzador **no oficial** para [LarpCity](https://github.com/larpcity/larp): lo instala, lo mantiene al día y lo abre con un clic. Está pensado para gente que no se lleva bien con los ordenadores.

**No contiene ni descarga archivos del juego.** Necesitas tu propia copia.

## Descarga

👉 **[LarpLauncher.exe](https://github.com/SrCapuchino/larp-launcher/releases/latest/download/LarpLauncher.exe)** (Windows 10/11, portable, no hay que instalar nada)

1. Pon `LarpLauncher.exe` en una carpeta propia, por ejemplo `D:\Juegos\Larp Launcher`, y ábrelo.
   Si Windows dice «Windows protegió su PC», pulsa **Más información → Ejecutar de todas formas**.
2. Elige dónde instalar y dónde está tu juego.
3. Pulsa **Instalar** y después **Jugar**.

El launcher se actualiza solo, y también LarpCity, cada vez que lo abres. Tus partidas no se tocan.

## Qué hace

- Descarga el paquete oficial de LarpCity que va con tu gráfica (NVIDIA o AMD) desde sus [Releases](https://github.com/larpcity/larp/releases) y comprueba su SHA-256.
- **Versiones de LarpCity** (Ajustes): *Con arreglos*, por defecto, pone la de número más alto entre estables, versiones de arreglos que salen como pre-release y candidatas (`-rc.N`), sin las builds de diagnóstico (`-testN`). *Estables* solo pone la marcada como «Latest» y *De pruebas*, la última publicada. Antes de actualizar lee en las notas de la versión («Shader cache impact») si vuelve a preparar los gráficos desde la que tienes y, si es así, pregunta. En Ajustes se puede volver a la versión anterior; la que falló no se reinstala hasta que salga una más nueva.
- Configura la carpeta del juego, aplica el ajuste del driver de NVIDIA (`nv-profile`) y marca la gráfica de alto rendimiento en los portátiles.
- Arranca LarpCity igual que su `launch.ps1` (lee sus variables y argumentos), en modo Series S o Series X, y añade las opciones avanzadas que elijas. Si una versión trae un `launch.ps1` que no sabe reproducir, usa el script tal cual.
- **Gráficos:** perfiles (Mínimo, Bajo, Equilibrado, Alto, Ultra) y cada ajuste por separado: los de `settings.ini` (los mismos del menú F10), los de `options.ini` y variables `LARP_*` al arrancar.
- **Rendimiento:** mira tu PC (gráfica, VRAM, RAM, memoria virtual, disco, driver) y recomienda un perfil. Después de jugar lee `logs\play.log` y dice a cuántos fps fue, cuánta memoria de vídeo usó y qué cambiar, con un botón para aplicarlo. Mientras juegas enseña el progreso de la preparación de gráficos.
- Si el juego se cierra con un error, explica qué hacer y crea el informe de errores (`zip-logs`).
- **Mods (opcionales):** un catálogo en [`mods/catalog.json`](mods/catalog.json). Cada mod se descarga de una versión fijada y se comprueba su SHA-256; al activarlo se pone en su sitio (p. ej. `Larp\bin\winmm.dll`) al pulsar Jugar, y al quitarlo se borra solo lo que puso el launcher. Sus ajustes se cambian desde la pestaña Mods. El primero: [Mandy Love](https://github.com/Cosatal/Mandy-love), de Cosatal.
- **Estadísticas y vitrina:** horas jugadas (las sesiones anteriores se sacan una vez de `LarpLauncher.log`), misiones (el título de la cabecera de cada guardado, que es lo único sin cifrar; con el juego abierto se leen solo esas cabeceras una vez por minuto), las fotos del móvil del juego (`data\7952987A\storage\GA411_*` llevan un JPEG dentro; se copian a `Larp\estadisticas\fotos`) y 18 trofeos propios del launcher. Todo en `Larp\estadisticas`, que las actualizaciones no tocan. Los logros de Xbox no se pueden conceder fuera de Xbox Live, y el progreso del juego (especies, coleccionables) va cifrado en el guardado.
- **Partidas:** el juego siempre sigue por el último guardado, así que el launcher guarda varias partidas en `Larp\partidas` y pone la elegida en `Larp\data\7952987A\saves` antes de jugar. Al cerrar el juego copia el progreso de vuelta. Importa y exporta `.zip` (formato `data\7952987A\saves`), deja seguir desde un guardado concreto y hace copia de seguridad antes de cada cambio.

## Para desarrollar

- `build.cmd` compila `..\dist\LarpLauncher.exe` (WPF, .NET Framework 4.8) con el compilador Roslyn de Visual Studio o sus Build Tools. La primera vez genera `assets\logo.ico` con el propio launcher.
- `LarpLauncher.exe --captura <base>` guarda una captura de cada página (`<base>-inicio.png`…) sin tocar nada.
- **Añadir un mod:** una entrada en `mods/catalog.json` (sube `Version`) con la URL fijada a un commit o release, el destino dentro de `Larp`, el SHA-256 y el tamaño. Los launchers la leen del repo sin publicar versión nueva (si piden una versión mínima del launcher, `MinLauncher`). `LarpLauncher.exe --prueba-mods <carpetaDePrueba> <log>` prueba descargar, activar, ajustar y quitar sin abrir el juego.
- `LarpLauncher.exe --prueba-arranque <carpetaInstalación> <log>` dice si el launcher sabe reproducir el `launch.ps1` instalado.
- `.\publicar.ps1 1.0.1 "cambios"` publica una versión nueva. Hace falta [GitHub CLI](https://cli.github.com/) con la sesión iniciada.
- `LarpLauncher.exe --prueba <carpetaInstalación> <carpetaJuego> <log>` prueba la instalación y la actualización sin abrir el juego.
- `LarpLauncher.exe --prueba-canales <carpetaDePrueba> <salida>` comprueba contra GitHub qué versión elige cada canal, cómo lee el impacto en los gráficos y el paso del ini viejo.
- `LarpLauncher.exe --preparar <carpetaJuego> <log> [partida.zip nombre]` hace lo mismo que «Instalar y preparar» sin ventana, junto al exe, y si se le da importa una partida y la deja elegida.
