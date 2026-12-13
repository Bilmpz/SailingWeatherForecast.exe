# SailingWeatherForecast.exe

Et lille ikon ved uret i Windows, der viser vinden ved din havn lige nu.

Version 1.0.0 · Windows 10 og 11 · data fra DMI og Niord · ingen konto, ingen API-nøgler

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

## Datakilder

| Data | Kilde |
| --- | --- |
| Vind, vindstød og temperatur lige nu | DMI's målestationer inden for 20 km. Ellers DMI's prognose for den aktuelle time. |
| Prognose for vind, stød og temperatur | DMI HARMONIE |
| Bølger | DMI WAM |
| Vandstand | Nærmeste vandstandsmåler (DMI og Kystdirektoratet). Ellers DMI's stormflodsmodel. |
| Advarsler | Niord: navigationsadvarsler og Efterretninger for Søfarende |

En havn rammer ofte et punkt, der er land i modellen. Så bruges det nærmeste punkt på vandet få kilometer ude.

Vind- og bølgeretning er den retning, de kommer fra. Pilen i panelet peger den vej, vinden blæser.

## Ikke til navigation

Sejlvejr er et hjælpemiddel til planlægning. Modeller kan tage fejl, og målere kan falde ud. Brug DMI's farvandsudsigt, gældende varsler, søkort og dit eget skøn, før du sejler.

## Udvikling

Kræver .NET 8 SDK.

```powershell
dotnet test tests/Sejlvejr.Tests/Sejlvejr.Tests.csproj --filter "Category!=Live"   # uden netværk
dotnet test tests/Sejlvejr.Tests/Sejlvejr.Tests.csproj --filter "Category=Live" --logger "console;verbosity=detailed"   # rigtige data
dotnet run --project src/Sejlvejr
```

Én fil til udgivelse:

```powershell
dotnet publish src/Sejlvejr/Sejlvejr.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

Et tag som `v1.0.0` bygger og udgiver `sejlvejr.exe` automatisk.

| Mappe | Indhold |
| --- | --- |
| `src/Sejlvejr.Core` | Datakilder, sejlvindue, beskeder og indstillinger. Ingen Windows-afhængigheder. |
| `src/Sejlvejr` | Ikonet, panelet og indstillingsvinduet (WPF). |
| `tests/Sejlvejr.Tests` | Test af kernen, med og uden netværk. |

## Licens

MIT. Data tilhører DMI og de danske myndigheder bag Niord og bruges på deres vilkår for åbne data.
