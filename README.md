# Monitor Overlay

[**Descargar la última versión**](https://github.com/PhamNukz/Monitor-Overlay/releases/latest) · [English](#english)

Overlay para Windows con los FPS, las temperaturas y el uso de CPU, GPU, VRAM y RAM. Lo pones donde quieras, del tamaño y con la letra que quieras.

![Vista previa](preview.png)

## Instalar

1. Instala [MSI Afterburner](https://www.msi.com/Landing/afterburner/graphics-cards), que incluye RivaTuner Statistics Server, y deja los dos abiertos.
2. Descarga `MonitorOverlay.exe` desde [la última versión](https://github.com/PhamNukz/Monitor-Overlay/releases/latest) y ábrelo. No se instala. Necesita Windows 10 u 11 de 64 bits.

**Windows dice que protegió tu PC:** el programa no tiene firma digital. Puedes revisar el código aquí mismo. Para abrirlo: *Más información → Ejecutar de todas formas*.

**El antivirus lo bloquea:** no lo permitas a ciegas. Descárgalo solo desde esta página y compara su huella (*Get-FileHash* en PowerShell) con el *sha256* que muestra GitHub junto al archivo. Si aun así lo bloquea, avísanos en *Issues*.

## Usar

| Acción | Cómo |
|---|---|
| Mover | Arrastrar |
| Cambiar el tamaño | Esquina inferior derecha o rueda del mouse |
| Letra, diseño, fondo y sensores | Clic derecho |
| Fijarlo para jugar / editarlo | Ctrl+Shift+F9 |
| Ocultar / mostrar | Ctrl+Shift+F10 |
| Alternar entre tu panel y RivaTuner dentro del juego | Ctrl+Shift+F11 |
| Pasar al siguiente perfil | Ctrl+Shift+F8 |

**Perfiles:** clic derecho → *Perfil* → *Nuevo perfil*. Parte como copia de lo que ves, y desde ahí cada perfil guarda solo sus cambios: posición, tamaño, letra, diseño y sensores. Con el juego abierto puedes elegir *Activar solo al abrir…* para que ese perfil se ponga solo con ese juego y vuelva el anterior al cerrarlo.

**Al cerrar el juego:** si el perfil está vinculado a ese juego, el overlay se cierra. Si no, se oculta junto al reloj y vuelve al abrir otro juego. Se cambia en *Perfil → Al cerrar el juego*.

**Abrir y cerrar junto con el juego:** con un perfil vinculado, activa esta opción en *Perfil*. El overlay parte con Windows, espera junto al reloj sin panel, aparece cuando se abre el juego y se va cuando lo cierras.

**Diseño de barras:** viene en 2 filas de 3. En *Distribución* eliges otra tabla: 3 filas de 2, 6 filas de 1, 1 fila de 6… Arrastra los separadores para darle a cada columna su propio ancho. Con *Mover barras de lugar*, o con Ctrl apretado, arrastras cada barra a la casilla que quieras; si está ocupada, se intercambian.

**En pantalla completa exclusiva** Windows no deja mostrar otra ventana encima, así que RivaTuner dibuja los datos dentro del juego. El cambio es automático y necesita *Show On-Screen Display* en ON. Ahí se mueve con Ctrl+Shift+Flechas y cambia de tamaño con Ctrl+Shift+RePág / AvPág.

**Si algo sale en `--`:**
- Temperatura o watts de la CPU: actívalos en Afterburner → Configuración → Monitoreo.
- FPS: RivaTuner tiene que estar abierto antes que el juego.

## Actualizar

La app le pregunta a GitHub si hay una versión nueva y te avisa cuando no estás jugando. Se actualiza con un clic, conserva tus ajustes y nunca lo hace sin que lo aceptes. También puedes buscarla desde el ícono junto al reloj.

## Qué hace y qué no

Lee los datos que Afterburner y RivaTuner publican en memoria compartida. No lee ni modifica los juegos. Solo se conecta a internet para consultar y descargar versiones desde GitHub.

## English

Movable, resizable overlay for Windows showing FPS, temperatures and CPU, GPU, VRAM and RAM usage. It needs MSI Afterburner and RivaTuner Statistics Server running. Download `MonitorOverlay.exe` from [the latest release](https://github.com/PhamNukz/Monitor-Overlay/releases/latest) and open it. Drag to move, use the corner or mouse wheel to resize, right-click for options. The interface is in Spanish.

## Publicar una versión

1. Cambia la versión al inicio de `MonitorOverlay.cs` y escribe los cambios en `CHANGES.md`.
2. Sube los cambios. GitHub compila y prueba la app en Windows.
3. Usa *Actions → Release → Run workflow*.

---
Proyecto independiente, sin relación con MSI, Guru3D ni RivaTuner.
