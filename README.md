# Rampa

Lanzador **no oficial** para [Vodka Continued](https://git.gtahub.st/ClemEsBot1/vodka-continued), que sigue a VODKA desde que el original cerró: lo instala con sus componentes, lo mantiene al día y lo abre con un clic. Está pensado para gente que no se lleva bien con los ordenadores.

**No contiene ni descarga archivos del juego.** Necesitas tu propia copia. VODKA solo funciona con gráficas **NVIDIA RTX**.

## Descarga

👉 **[LarpLauncher.exe](https://github.com/SrCapuchino/larp-launcher/releases/latest/download/LarpLauncher.exe)** (Windows 10/11, portable, no hay que instalar nada)

1. Pon `LarpLauncher.exe` en una carpeta propia, por ejemplo `D:\Juegos\Rampa`, y ábrelo.
   Si Windows dice «Windows protegió su PC», pulsa **Más información → Ejecutar de todas formas**.
2. Elige dónde instalar y dónde está tu juego.
3. Pulsa **Instalar** y después **Jugar**.

El launcher se actualiza solo, y también VODKA, cada vez que lo abres. Tus partidas no se tocan.

El archivo se sigue llamando `LarpLauncher.exe` (y el repositorio `larp-launcher`) porque así lo buscan para actualizarse las versiones que ya se han repartido. Hasta la v1.6 el launcher usaba [LarpCity](https://github.com/larpcity/larp).

## Qué hace

- Descarga `vodka-continued-win64.zip` de las [Releases de Vodka Continued](https://git.gtahub.st/ClemEsBot1/vodka-continued/releases), comprueba su SHA-256 (el de su `SHA256SUMS.txt`; sin huella no instala) y lo pone en `Rampa\motor`. Después ejecuta el `scripts\get-runtimes.ps1` del propio VODKA, que baja de sus autores las versiones fijadas de Direct3D 12 Agility, DLSS, Streamline, MFG-Unlocker, FSR, XeSS y SDL3, y comprueba su SHA-256 y su firma. No instala `vodka-launcher.exe`: Rampa hace su papel.
- **Actualizaciones:** la versión más nueva de VODKA. Antes de actualizar lee las notas de todas las versiones entre la que tienes y la nueva: si alguna vuelve a preparar los gráficos (o no lo dicen), pregunta. Una actualización solo cambia `Rampa\motor`: quita `shader-replace` entero y los archivos que el paquete anterior traía y el nuevo no (`motor\paquete.txt`), y no vuelve a bajar los componentes que ya están bien. En Ajustes se puede volver a la versión anterior (la que falló no se reinstala hasta que salga una más nueva), **elegir** cualquiera de las 10 estables más recientes (si es anterior a la última, la última no se instala sola hasta que salga otra) y **reparar** la que tienes.
- Arranca `vodka-continued.exe` (el motor de dibujo «Legacy»; «Native» no se instala) igual que el launcher de VODKA (`process.rs`, `prepare_command`): las mismas variables `LARP_*` y argumentos (`run … --execute --console series-s|series-x [--stream-budget N] -- [-skipToIIS]`), con las carpetas de Rampa, y añade las opciones avanzadas que elijas. La excepción es `LARP_SUBRENDER_WORKERS`: el launcher de VODKA pone 8 siempre y Rampa no la pone, para que VODKA (desde la 0.7.3) ajuste los hilos de dibujado al procesador (6 con 12 hilos o menos). Antes, si hace falta, pone el perfil del driver de NVIDIA (`vodka.exe nvprofile`, con permiso de administrador) y avisa si falta Visual C++.
- **Copias:** antes de cada cambio de versión copia partidas, ajustes, controles y logros a `Rampa\copias\*.zip` y comprueba cada archivo; si algo no coincide, no actualiza. También a mano, en Ajustes. Al dejar el VODKA original (v0.x), que ya no se puede descargar, guarda su paquete en `Rampa\motores\` para poder volver.
- **Desde LarpCity:** al abrir la v2, `data`, `partidas`, `estadisticas` y `mods` pasan de `Larp\` a `Rampa\` (se mueven, no se copian; nunca mezcla ni pisa: si algo está en los dos sitios, lo deja y avisa) y se instala VODKA. Lo que dejó LarpCity (`Larp\` con el programa y su caché de gráficos, `Larp-descarga`) se borra con un botón; nunca borra una carpeta con partidas dentro.
- **Gráficos:** perfiles (Patata, Mínimo, Bajo, Equilibrado, Alto, Ultra) y cada ajuste por separado: los de `settings.ini` (los mismos del menú F10, incluidos fps, ventana y HDR) y variables `LARP_*` al arrancar (entre ellas `LARP_RT=off`, «Trazado de rayos» apagado: VODKA traza contra un TLAS vacío y no construye BVH; más fps en gráficas justas, peores interiores; el análisis lo propone solo cuando todo lo demás ya está al mínimo).
  La resolución va con `LARP_RESOLUTION` (VODKA no la lee de `settings.ini` y sin ella usa la del juego, 4K). Nada de lo que está en F10 se da por variable: VODKA dejaría el ajuste fijo y F10 no podría cambiarlo.
- **Rendimiento:** mira tu PC (gráfica, VRAM, RAM, memoria virtual, disco, driver, programación de GPU) y recomienda un perfil. Después de jugar lee `logs\play.log` y dice a cuántos fps fue, cuánta memoria de vídeo usó y qué cambiar, con un botón para aplicarlo. Con Reflex, el tiempo que el juego espera a la gráfica sale de las líneas `hitch:` (`reflex_ms`, `gpu_wait_ms`), porque «ms on the GPU» queda casi a 0. Con 8 GB o menos dice qué programas ocupan memoria de la gráfica (contador «GPU Process Memory» de Windows), y con 6 GB avisa al pulsar Jugar. Mientras juegas enseña el progreso de la preparación de gráficos y los fps (de `logs\play.log.err`: VODKA escribe su registro con hora por la salida de errores, y al cerrar el juego se junta al `play.log`). Si en la mayoría de la partida no hay tiempo de GPU (Reflex por Streamline, con la generación de fotogramas de DLSS), el uso de la gráfica queda como desconocido: no se da por 0 ni se culpa al procesador, y se propone un paso menos de reescalado como prueba.
- Si el juego se cierra con un error, explica qué hacer y crea un informe (`logs\informe-*.zip`: registros, ajustes y el PC; sin partidas).
- **Mods (opcionales):** un catálogo en [`mods/catalog.json`](mods/catalog.json). Cada mod se descarga de una versión fijada y se comprueba su SHA-256; al activarlo se pone en su sitio al pulsar Jugar (`bin/` en el catálogo es la carpeta de `vodka.exe`, `Rampa\motor`), y al quitarlo se borra solo lo que puso el launcher. Están [Mandy Love](https://github.com/Cosatal/Mandy-love), de Cosatal (`winmm.dll` junto a `vodka.exe`); [Logros](https://github.com/Sumo1433/SumoNoir-Achievements), de SumoNoir (`Rampa\motor\mods\Achievements.dll` más el pack en español de [`mods/logros-es`](mods/logros-es), que va en `Rampa\motor\mods\achievements`), [Radio Spotify](https://github.com/c4k3ss/GTA-VI-Spotify-Radio), de c4k3ss (`Rampa\motor\mods\vi_radio.asi`, con su actualización propia apagada), Radio Deezer, la misma con un cambio de Rampa para la app de Deezer ([`mods/radio-deezer`](mods/radio-deezer): el binario, su licencia y el parche), y Distancia de dibujado, de Rampa ([`mods/distancia`](mods/distancia): `Rampa\motor\mods\distancia.asi`, GPL-3, con su código): el juego (build 1.0.2.1) vuelve a poner su escala de LOD en 1.0 al cargar el mundo, y el mod la mantiene en la que elijas en `distancia.toml`; lo descubrió [AURA](https://github.com/nogueiraaaabb/aura), con las direcciones de VIctory-Hydra. [Modmee Character Editor](https://github.com/Modmee/modmee-character-editor) (experimental) se saca de los zips de sus autores, junto con el cargador de [VISE](https://github.com/letilav0/VISE) sin su menú; antes de activarlo se copian todas las partidas en `Rampa\partidas\_antes-de-modmee-*`. El registro de las 10 partidas anteriores queda en `Rampa\logs\anteriores`.
- **Estadísticas y vitrina:** horas jugadas, misiones (el título de la cabecera de cada guardado, lo único sin cifrar), las fotos del móvil del juego (se copian a `Rampa\estadisticas\fotos`) y 18 trofeos propios del launcher. Los logros de Xbox no se pueden conceder fuera de Xbox Live; con el mod Logros, los del juego (los que apunta en `Rampa\data\achievements\progress.txt`, con los nombres de su pack) salen debajo de la vitrina.
- **Partidas:** el juego siempre sigue por el último guardado, así que el launcher guarda varias partidas en `Rampa\partidas` y pone la elegida en `Rampa\data\7952987A\saves` antes de jugar. Al cerrar el juego copia el progreso de vuelta. Importa y exporta `.zip`, deja seguir desde un guardado concreto y hace copia de seguridad antes de cada cambio.

## Carpetas

```
<instalación>\Rampa\
  motor\          VODKA y sus componentes (lo único que cambian las actualizaciones)
  data\           partidas en uso (7952987A\saves) y ajustes de F10 (7952987A\settings.ini)
  cache\          gráficos ya preparados
  logs\           play.log e informes de errores
  partidas\ estadisticas\ mods\
  controles.ini   teclado y ratón (lo crea VODKA)
```

## Para desarrollar

- `build.cmd` compila `..\dist\LarpLauncher.exe` (WPF, .NET Framework 4.8) con el compilador Roslyn de Visual Studio o sus Build Tools. La primera vez genera `assets\logo.ico` con el propio launcher.
- `.\publicar.ps1 2.0.1 "cambios"` publica una versión nueva. Hace falta [GitHub CLI](https://cli.github.com/) con la sesión iniciada.
- Pruebas sin ventana (ninguna abre el juego):
  - `--prueba <carpetaInstalación> <carpetaJuego> <log>`: instala la penúltima versión de VODKA con sus componentes y actualiza a la última, comprobando que no toca partidas, caché, controles ni mods.
  - `--prueba-vodka <carpetaDePrueba> <salida>`: versiones en GitHub, lo que dicen sus notas de los gráficos, el paso del ini viejo y el paso desde LarpCity sobre una carpeta de mentira.
  - `--prueba-cambio <carpetaInstalación> <log>`: sobre una copia de una instalación con VODKA v0.x, pasa a Vodka Continued y vuelve, comprobando que partidas, ajustes, logros y mods quedan idénticos.
  - `--prueba-arranque <carpetaInstalación> <carpetaJuego> <salida>`: con qué variables y argumentos se arrancaría `vodka.exe`.
  - `--prueba-mods <carpetaDePrueba> <log> [carpetaMods]`: descargar, activar, ajustar y quitar los mods. Con la carpeta `mods` del repo, lo que se aloja en él (el pack de logros, la radio con Deezer, Distancia de dibujado) se copia de ahí: sus enlaces apuntan a la etiqueta de la versión y no existen hasta publicarla.
  - `--captura <base>`: una captura de cada página (`<base>-inicio.png`…).
- `--preparar <carpetaJuego> <log> [partida.zip nombre]` hace lo mismo que «Instalar» sin ventana, junto al exe, y si se le da importa una partida y la deja elegida.
- **Añadir un mod:** una entrada en `mods/catalog.json` (sube `Version`) con la URL fijada a un commit o release, el destino, el SHA-256 y el tamaño. Los launchers la leen del repo sin publicar versión nueva (si piden una versión mínima del launcher, `MinLauncher`). `SettingsAtStart` dice que el mod lee sus ajustes solo al arrancar el juego; `Fixed` son ajustes que el launcher deja siempre así en su archivo (por ejemplo, la actualización propia del mod apagada: los archivos los pone el launcher, y solo la versión revisada). Los comentarios del archivo de ajustes pueden ir con `;` o `#`.
