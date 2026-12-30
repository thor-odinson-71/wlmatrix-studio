# wlmatrix-studio

Lluvia de caracteres Matrix en todos los monitores, con una interfaz gráfica
de configuración.

[English](README.md) · [Deutsch](README.de.md)

wlmatrix-studio es una bifurcación independiente de wlmatrix, creado por
Asaf Saar. Añade soporte para varios monitores, vista previa en directo,
perfiles, un icono de bandeja opcional, gestión del servicio y máscaras de
imágenes o texto. La interfaz Avalonia/.NET está disponible en alemán, inglés
y español. Diseñado para GNOME con Wayland. **No es un bloqueador de pantalla**.

## Windows 11 x64 (estado de desarrollo)

La rama de desarrollo contiene un renderizador nativo para Windows, Studio y
un instalador de usuario sin firma. La CI común compila ambas plataformas desde
el mismo commit. Las pruebas de aceptación de Windows y la revisión del
antivirus siguen pendientes; los candidatos de CI no son versiones oficiales.
Consulte [MS09](studio/MS09_README.md).

## Instalación en Linux

Para una versión binaria publicada, descargue el
archivo correspondiente y su suma SHA-256 de la
[página de versiones](https://github.com/thor-odinson-71/wlmatrix-studio/releases).
Compruebe el archivo y extráigalo. En el directorio extraído ejecute:

```bash
python3 MS06_setup.py install
```

No necesita Rust, el SDK de .NET ni un entorno de ejecución .NET separado
para el paquete binario. Requiere Python 3, systemd de usuario, gdbus, flock
y las bibliotecas nativas de Linux. No utiliza sudo.

Como alternativa, puede instalar desde el código
fuente con Rust/Cargo, el SDK de .NET 10 y las bibliotecas de desarrollo de
Linux:

```bash
git clone https://github.com/thor-odinson-71/wlmatrix-studio.git
cd wlmatrix-studio
bash install.sh
```

Abra Matrix Screensaver Studio desde el menú de aplicaciones o ejecute
`~/.local/bin/matrix-studio`. Seleccione el idioma en la sección Studio y
reinicie completamente la aplicación.

## Varios monitores

Cada pantalla tiene su propia superficie renderizada por la CPU. La carga
de procesamiento aumenta generalmente con el número y la resolución de
las pantallas. Para reducir el uso de CPU, seleccione el modo de un solo
monitor en Studio o configure `monitors = "active"`. Si no se puede abrir
una pantalla, las demás ventanas siguen activas y se reintenta la pantalla
ausente en la próxima comprobación. Si no queda ninguna ventana a pantalla
completa, la sesión termina con un error.

## Actualización y desinstalación

Cierre Studio por completo antes de actualizar o desinstalar. Repita el
comando de instalación para actualizar. Desde el repositorio:

```bash
python3 studio/MS06_setup.py uninstall
```

Desde un paquete binario extraído, use `python3 MS06_setup.py uninstall`.
Se conservan los perfiles, la configuración, las preferencias y las copias
de seguridad. Consulte la [guía del instalador](studio/MS06_README.md).

## Licencia y créditos

Original: [wlmatrix, Asaf Saar](https://github.com/AsafSaar/wlmatrix), MIT.
Extensiones y Studio: thor-odinson-71 y colaboradores, MIT.
[Créditos](NOTICE.md) · [Licencia original](LICENSE) · [Licencia de las extensiones](studio/LICENSE).
