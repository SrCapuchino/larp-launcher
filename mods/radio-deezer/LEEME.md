# Radio Deezer

`vi_radio.asi` es [GTA VI Spotify Radio](https://github.com/c4k3ss/GTA-VI-Spotify-Radio) v0.3.2, de c4k3ss
(licencia MIT, ver `LICENSE`), con un cambio de Rampa: el ajuste `player = deezer` en `vi_radio.toml` hace que la
emisora siga a la app de Deezer para PC en lugar de a Spotify. `deezer.patch` es el cambio entero sobre la etiqueta
v0.3.2 del original.

- La emisora se llama Deezer y lleva su propio icono (barras blancas sobre morado, no el logo de Deezer).
- La sesión multimedia de Windows se busca por `deezer`; el sonido y el volumen, por `Deezer.exe`.
- Lo que solo existe en Spotify queda apagado con Deezer: la lista completa de artistas y la barra de volumen (se leen
  de la página de Spotify) y el volumen de los archivos locales.
- Con `player = deezer` no se actualiza sola: las versiones del original solo traen Spotify.

Compilar: en `asi\` del original, con el parche aplicado (`git am deezer.patch`), `cargo build --release` con el Rust
que fija `rust-toolchain.toml` (1.100.1); sale `target\release\vi_radio.dll`, que va como `vi_radio.asi`. Este se
compiló con `RUSTFLAGS` `--remap-path-prefix` (las rutas de las fuentes quedan como `/cargo`, `/rustup` y `/vi_radio`)
y `-C link-arg=/PDBALTPATH:vi_radio.pdb`, para que no lleve rutas del PC donde se hizo.

Probado fuera del juego con Deezer 8.0.10 (Microsoft Store): `cargo test --lib player::live -- --ignored --nocapture`
con `VI_RADIO_PLAYER=deezer` encuentra la sesión, captura el sonido de Deezer y su volumen en el mezclador.
