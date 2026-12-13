# Distancia de dibujado

Mod de Rampa para GTA VI (versión Xbox 1.0.2.1 con VODKA o larp). Mantiene fija la escala de distancia de detalle
del mundo: hasta dónde se ven los objetos con todo su detalle.

## Por qué hace falta

El juego guarda esa escala en un número (imagen + 0xA15E200) que lee en cada fotograma, y él mismo lo pisa: al
arrancar el mundo pone 1,0 (+0x1DF504D) y al iniciar otra parte lo pone a 0 (+0x5C7C855). Un valor que se ponga una
vez, como el de la opción de distancia de dibujado, se pierde. El mod lo vuelve a poner cuatro veces por segundo.

Lo descubrió [AURA](https://github.com/nogueiraaaabb/aura) (GPL-3.0), que lo mantiene igual; las direcciones son de
ToLIManl (VIctory-Hydra). El código de este mod es de Rampa.

## Ajustes (`distancia.toml`, junto a `distancia.asi`)

- `distancia = 0.75`: la escala que se mantiene, de 0.25 a 2 (1 es la del juego). Menos, menos detalle a lo lejos y
  menos trabajo para la gráfica y el procesador. Se aplica al momento.
- `distancia = mirar`: no cambia nada; solo apunta en `distancia.log` lo que deja ahí el juego.

`distancia.log` dice si encontró el juego, qué valor había y cuántas veces lo ha tenido que volver a poner.

## Compilar

Con Rust (la versión de `fuente/rust-toolchain.toml`), en `fuente/`: `cargo build --release`. El resultado,
`target/release/distancia.dll`, se renombra a `distancia.asi`. Pruebas: `cargo test --lib`.

## Licencia

GPL-3.0-or-later (`LICENSE`).
