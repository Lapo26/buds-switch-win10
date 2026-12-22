# Buds Switch para Windows 10

![Buds Switch](captura.png)

App pequeña para usar los Galaxy Buds4 Pro conectados a la vez a un PC con Windows 10 y a otro
dispositivo, sin Galaxy Connect (que pide Windows 11 y Bluetooth 5).

## Qué hace

- **Doble conexión:** activa en los Buds la marca que les permite mantener dos dispositivos conectados.
  La vuelve a escribir en cada conexión, porque los Buds pueden perderla al apagarse en el estuche.
- **Traer y soltar** los Buds con un botón o con `Ctrl+Alt+B`.
- **Auto:** los conecta solos cuando suena algo en el PC. Recuerda si lo dejaste encendido.
- **Batería** de cada auricular.
- Inicio con Windows, escondida junto al reloj (se cambia con clic derecho en el icono).

## Instalar

1. Empareja los Buds en la configuración de Bluetooth de Windows.
2. En el teléfono, activa "Conexión fluida" y "Cambio automático" en los ajustes de los Buds.
3. En PowerShell, dentro de esta carpeta:

```powershell
.\compilar.ps1
.\instalar.ps1
```

`instalar.ps1` copia la app a `%USERPROFILE%\BudsSwitch` y la activa al iniciar Windows.
Para quitarla: desmarca "Iniciar con Windows", elige "Salir" y borra esa carpeta.

## Qué está probado

Probada en un solo equipo: Windows 10 22H2, Bluetooth 4.2 (Qualcomm QCA61x4) y Galaxy Buds4 Pro.

- Los Buds aceptan la marca e informan dos dispositivos conectados.
- Funcionan el botón, el atajo y el modo Auto.
- **Sin probar:** el paso del sonido entre el teléfono y el PC, las llamadas y otros modelos de Buds.

Los Buds se buscan por la palabra "Buds" en su nombre de Bluetooth. No es una función oficial: una
actualización de los Buds podría hacer que deje de funcionar.

## Créditos

El mensaje de doble conexión y el formato del canal los documentaron estos proyectos:

- [id6917824/galaxy-buds-multipoint](https://github.com/id6917824/galaxy-buds-multipoint)
- [timschneeb/GalaxyBudsClient](https://github.com/timschneeb/GalaxyBudsClient)
- [furkanisikay/BudsSwitch](https://github.com/furkanisikay/BudsSwitch), otro proyecto con el mismo nombre y
  más funciones. Este no está relacionado con él.

Sin relación con Samsung. "Galaxy Buds" es una marca de Samsung Electronics.

## Licencia

[MIT](LICENSE)
