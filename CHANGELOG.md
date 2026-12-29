# Changelog

Todas las versiones de QuickPreview y los cambios que incluye cada una.

> Este proyecto fue diseñado y desarrollado con asistencia de **Claude** (Anthropic).
> El flujo de trabajo completo — arquitectura, código, empaquetado MSIX, Store submission
> y corrección de bugs — se planteó y ejecutó en colaboración con IA.

---

## [1.0.7] — 2026-12-28

### Corregido
- Fotos y video se ajustan al tamaño de la ventana y a pantalla completa, sin barras de desplazamiento. La rueda acerca hacia el cursor.
- "Iniciar con Windows" en la versión de Microsoft Store usa una tarea de inicio de Windows; el acceso directo anterior se migra. En la versión ZIP se repara si la carpeta cambió.
- El texto de la barra de estado ya no se encima en ventanas angostas.
- Cerrar la vista previa mientras arranca el visor de documentos ya no registra un error `E_ABORT`.

### Añadido
- Interfaz en español e inglés: sigue el idioma de Windows y se puede cambiar en "Acerca de".
- DNG lineales comprimidos en JPEG XL (Topaz, Lightroom) a resolución completa; requiere "JPEG XL Image Extension" (Windows 11 24H2). Los colores se igualan a la miniatura del archivo.
- Vista previa de PSD y PSB (imagen compuesta; requiere "Maximizar compatibilidad" en Photoshop).
- DNG y otros RAW muestran el JPEG incluido en el archivo, sin necesidad de codec.

---

## [1.0.6] — 2026-12-22

### Corregido
- La vista previa se abre al frente sin quitarle el teclado al Explorador, y pasa detrás al cambiar de app.
- Las capturas de pantalla funcionan con la vista previa abierta.
- Videos verticales con la orientación correcta, pantalla completa que escala y sin barra de desplazamiento.
- Los atajos solo actúan si el Explorador o la vista previa tienen el teclado; ya no se quedan con teclas de otras apps.
- TXT, XML, CSV, XLSX, DOCX y LOG ya no fallan: el filtro de navegación cancelaba el contenido propio.
- Documentos de más de 2 MB de HTML, archivos con `#` en el nombre y texto ANSI.
- Barra de avance de video y audio; el audio se detiene al cambiar de archivo.
- Las flechas siguen el orden de la carpeta (nombre, fecha, etc.), incluido el Escritorio y las pestañas de Windows 11.

### Añadido
- El preview sigue la selección del Explorador (clic o flechas) mientras está abierto.
- Vista previa de `.xls`.
- Registro local de errores en `%LOCALAPPDATA%\QuickPreview\error.log`.

---

## [1.0.5] — 2026-08-02

### Añadido
- **Markdown (.md, .markdown)** — renderizado completo con Markdig: tablas, listas de tareas, bloques de código, autolinks, blockquotes y más; tema oscuro.
- **Archivos de compresión (.rar, .7z, .tar, .gz, .tgz, .bz2, .xz)** — tabla de contenidos con nombre, tamaño y fecha de modificación por cada entrada (vía SharpCompress); indicador de formato y totales sin comprimir / comprimido.
- **RTF (.rtf)** — extrae el texto plano del formato RTF usando el parser nativo de WPF (`FlowDocument`) y lo muestra con el mismo estilo tipográfico del resto de la app.

---

## [1.0.4] — 2026-08-02

### Corregido
- **CSV (y cualquier archivo de texto) mostraba "operation canceled"** — WebView2 dispara `NavigationCompleted` con `OperationCanceled` cuando una navegación previa (`about:blank` inicial) es cancelada por la nuestra; ahora se ignora silenciosamente, esperando el `NavigationCompleted` real.
- **Tecla F activaba pantalla completa en cualquier app** — F no tenía chequeo de ventana activa; ahora requiere que el Explorador o la propia ventana de preview tengan el foco.
- **Flechas también actuaban desde cualquier app** — las flechas ya requerían que Explorer tuviera el foco, pero no reconocían cuando la ventana de preview era la activa. Ahora también funcionan cuando la ventana de preview está en primer plano.

---

## [1.0.3] — 2026-08-02

### Corregido
- **Ventana siempre encima** — eliminado `Topmost` en ambas ventanas; ahora pueden quedar detrás de otras apps.
- **Drag no funcionaba** — bug en la implementación manual de arrastre: usaba coordenadas relativas a la ventana, que al moverse producían un delta ~0. Ahora usa `PointToScreen` (píxeles físicos de pantalla) con ajuste por DPI.
- **Tecla Espacio cerraba el preview aunque otra app tuviera el foco** — ahora Space solo actúa si la ventana activa es el Explorador de Windows o la propia ventana de preview; en cualquier otra app el Espacio pasa sin interceptarse.
- **Archivos `.AI` causaban crash / cierre inesperado** — nuevo `AiDocHandler`: detecta la cabecera `%PDF-` en tiempo real; si el archivo es PDF-compatible lo renderiza copiándolo a un `.pdf` temporal; si no, muestra el mensaje de "formato no compatible" en lugar de cerrarse.
- **Archivos `.PSD` mostraban pantalla negra** — `NavigationCompleted` ahora verifica `IsSuccess`; si la navegación falla muestra un mensaje de error legible en lugar de un WebView vacío.

### Añadido
- **Navegación con ↑↓←→** — las flechas arriba y abajo también navegan entre archivos (además de izquierda/derecha ya existentes).
- Hint en barra de estado actualizado: `↑↓←→ navegar`.

---

## [1.0.2] — 2026-06-28

### Corregido
- **Archivos TXT con texto ilegible** — `StreamReader` con detección automática de BOM (UTF-8/UTF-16/UTF-32) en lugar de `Encoding.UTF8` forzado; corrige archivos ANSI y otras codificaciones.
- **Videos a ~4 fps** — `AllowsTransparency="True"` obliga a WPF a usar compositing por software (GDI layered window), eliminando la aceleración GPU del `MediaElement`. Las ventanas de video se crean sin transparencia en el constructor (antes de que se cree el HWND).
- **Archivos Adobe (.psd, .psb, .eps, .indd, etc.) sin soporte aparente** — mensaje informativo diseñado para cada formato, explicando que requieren su app de Adobe y ofreciendo el botón "Abrir con…".
- **Texto del footer/estado con bajo contraste** — colores de hint text, FileInfoText y LoadingText aumentados de `#555`/`#666` a `#909090`/`#AAAAAA`.

### Añadido
- Soporte visual para `.AI` — ruta a visor PDF (PDF-compatible por defecto en Illustrator moderno).
- Botón **↗ Abrir con** en la barra de título de DocumentPreviewWindow.

---

## [1.0.1] — 2026-06-22

### Corregido
- **Auto-inicio con Windows no funcionaba** — la clave de registro `HKCU\Run` está virtualizada en paquetes MSIX y nunca se lee al arrancar. Cambiado a acceso directo `.lnk` en la carpeta Startup del usuario (no virtualizada).
- **Crash / error de firma al instalar el MSIX localmente (0x800B010A)** — `Pack-MSIX.ps1` ahora genera un certificado autofirmado (`New-SelfSignedCertificate`) y firma el paquete con `signtool.exe` automáticamente. El certificado `.cer` puede importarse una sola vez a `Cert:\LocalMachine\Root` para habilitar la instalación local.

### Añadido
- **Instancia única** — `Mutex` global evita que se ejecuten múltiples copias si el acceso directo de Startup y el lanzamiento manual coinciden.
- **Notificación de primera ejecución** — globo de bandeja que explica cómo usar la app, mostrado una única vez (flag en `%LOCALAPPDATA%\QuickPreview\firstrun.done`). Se cierra solo tras 5 segundos.

---

## [1.0.0] — 2026-06-16

### Primera versión pública

- Preview de imágenes, RAW, vídeo, audio, PDF, Office (DOCX/XLSX/PPTX), SVG, fuentes (TTF/OTF), archivos ZIP y más de 50 lenguajes de código.
- Teclas `Espacio` / `Esc` / `← →` / `F` / `↗`.
- Zoom y paneo en imágenes con rueda del ratón.
- Pantalla completa (`F`).
- Botón "Abrir con app predeterminada" (↗).
- Preview desde el escritorio de Windows (SysListView32 cross-process).
- Ícono en bandeja del sistema con menú: "Iniciar con Windows", "Acerca de…", "Salir".
- Empaquetado MSIX listo para Microsoft Store.
- Política de privacidad publicada en GitHub Pages.
