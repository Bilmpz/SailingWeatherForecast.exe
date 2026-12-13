# SailingWeatherForecast.exe

Et lille ikon ved uret i Windows, der viser vinden ved din havn lige nu.

Version 1.0.1 · Windows 10 og 11 · data fra DMI og Niord · ingen konto, ingen API-nøgler

## Hvad den gør

- **Ikonet** viser vinden i hele m/s. Det er grønt inden for dine grænser, gult tæt på dem og rødt over dem.
- **Klik på ikonet** for vind og retning, vindstød, temperatur, vandstand og bølger, en graf over de næste 12 timer, næste sejlvindue og advarsler i nærheden.
- **Hold musen over ikonet** for et hurtigt overblik.
- **Windows giver besked**, når der åbner sig et sejlvindue inden for det næste døgn, og når der kommer en ny navigationsadvarsel eller Efterretning for Søfarende i nærheden.

Standard er Snekkersten Havn. Højreklik på ikonet og vælg **Indstillinger** for at skifte havn eller ændre dine grænser.

## Installation

Hent `sejlvejr.exe` under [Releases](https://github.com/Bilmpz/sejlvejr.exe/releases), og dobbeltklik. Der er intet at installere.

Første gang viser Windows måske "Windows beskyttede din pc", fordi filen ikke er signeret. Klik **Flere oplysninger** og derefter **Kør alligevel**.

Ikonet kan være gemt under pilen ved uret. Træk det ud på proceslinjen, så det altid er synligt.

Sejlvejr starter selv med Windows. Det slås fra i højrekliksmenuen.

## Indstillinger

| Indstilling | Standard |
| --- | --- |
| Havn | Snekkersten Havn (56,0079 °N, 12,5889 °Ø) |
| Vind | højst 10 m/s |
| Vindstød | højst 14 m/s |
| Bølger | højst 1,0 m |
| Sejlvindue | mindst 2 timer i træk |
| Advarsler | inden for 15 km |

Ikonet bliver gult ved 80 % af en grænse. Data hentes hvert kvarter, og når computeren vågner.

Indstillingerne ligger i `%APPDATA%\Sejlvejr`.

## Licens

MIT. Data tilhører DMI og de danske myndigheder bag Niord og bruges på deres vilkår for åbne data.
