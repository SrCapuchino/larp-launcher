# Larp Launcher

Lanzador **no oficial** para [LarpCity](https://github.com/larpcity/larp): lo instala, lo mantiene al día y lo abre con un clic. Está pensado para gente que no se lleva bien con los ordenadores.

**No contiene ni descarga archivos del juego.** Necesitas tu propia copia.

## Descarga

👉 **[LarpLauncher.exe](https://github.com/SrCapuchino/larp-launcher/releases/latest/download/LarpLauncher.exe)** (Windows 10/11, portable, no hay que instalar nada)

1. Pon `LarpLauncher.exe` en una carpeta propia, por ejemplo `D:\Juegos\Larp Launcher`, y ábrelo.
   Si Windows dice «Windows protegió su PC», pulsa **Más información → Ejecutar de todas formas**.
2. Elige dónde instalar y dónde está tu juego.
3. Pulsa **Instalar y preparar todo** y después **JUGAR**.

El launcher se actualiza solo, y también LarpCity, cada vez que lo abres. Tus partidas no se tocan.

## Qué hace

- Descarga el paquete oficial de LarpCity que va con tu gráfica (NVIDIA o AMD) desde sus [Releases](https://github.com/larpcity/larp/releases) y comprueba su SHA-256.
- Configura la carpeta del juego, aplica el ajuste del driver de NVIDIA (`nv-profile`) y marca la gráfica de alto rendimiento en los portátiles.
- Arranca con el `launch.ps1` del propio paquete, en modo Series S o Series X.
- Si el juego se cierra con un error, explica qué hacer y crea el informe de errores (`zip-logs`).
- **Partidas:** el juego siempre sigue por el último guardado, así que el launcher guarda varias partidas en `Larp\partidas` y pone la elegida en `Larp\data\7952987A\saves` antes de jugar. Al cerrar el juego copia el progreso de vuelta. Importa y exporta `.zip` (formato `data\7952987A\saves`), deja seguir desde un guardado concreto y hace copia de seguridad antes de cada cambio.

## Para desarrollar

- `build.cmd` compila `..\dist\LarpLauncher.exe` con el `csc.exe` que ya trae Windows (.NET Framework 4, C# 5).
- `.\publicar.ps1 1.0.1 "cambios"` publica una versión nueva. Hace falta [GitHub CLI](https://cli.github.com/) con la sesión iniciada.
- `LarpLauncher.exe --prueba <carpetaInstalación> <carpetaJuego> <log>` prueba la instalación y la actualización sin abrir el juego.
