# MandanHeat for AJAZZ / Mirabox keypads

Live MandanHeat metrics on the keys of an AJAZZ or Mirabox keypad that uses the **Stream Dock** app.
Tested on an AJAZZ AKP153E with Stream Dock AJAZZ 3.10.191.0421 on Windows 11. Needs MandanHeat 1.8.0 or later.

![Widgets](docs/widgets.png)

Widgets: CPU, GPU, GPU hot spot, liquid cooling, game FPS, CPU and GPU usage, RAM, drives (one or two per key) and fans.
Colours change with the temperature, and the limits can be set for each key. Pressing a key shows or hides MandanHeat.
The text on the keys is in Spanish.

## Install

1. In MandanHeat, turn on **⚙ Settings → General → Share metrics with other programs on this PC**.
2. Quit Stream Dock from its icon next to the clock.
3. Unzip [`instalador/MandanHeat-AJAZZ.zip`](instalador/MandanHeat-AJAZZ.zip) into `%AppData%\HotSpot\StreamDock\plugins`.
4. Open Stream Dock and drag the keys from the **MandanHeat** group.

For a single drive, write part of its name (for example `SN850X`) in the key's settings.

## Build

```
npm install
npm test
npm run build
```
