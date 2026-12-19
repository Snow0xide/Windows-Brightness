# WBrightness

[English](README.md) · **Italiano**

Regola la luminosità di ogni schermo dalla tray di Windows, anche sui monitor che non la supportano:
sopra a ogni schermo c'è una finestra nera, attraversabile dal mouse, e lo slider ne cambia l'opacità.

## Uso

Avvia `WBrightness.exe`. Non c'è niente da installare: serve Windows 11, oppure Windows 10 dalla versione 1903.

- **Click sul sole nella tray**: apre il widget. Scegli lo schermo e muovi lo slider (anche con rotella e frecce). Esc o un click altrove lo chiudono.
- **Tasto destro sul sole**: riporta tutti gli schermi al 100% (*Set all screens to 100%*), avvio con Windows (*Start with Windows*), chiusura (*Exit*). L'interfaccia è in inglese.
- Windows 11 nasconde le icone nuove dietro la freccetta `^`: trascina il sole sulla barra per averlo sempre visibile. Anche riavviare l'exe mentre è già attivo apre il widget.

La luminosità di ogni schermo viene ricordata. Il minimo è 10%, per non restare mai al buio completo. Uscendo, gli schermi tornano normali.

## Limiti dell'overlay

- Menu Start, centro notifiche, schermata di blocco e richieste UAC stanno sopra a qualsiasi finestra normale: restano a luminosità piena.
- Il puntatore del mouse non viene scurito.
- I giochi in *schermo intero esclusivo* non vengono scuriti; quelli in finestra senza bordi sì.
- Scurisce l'immagine, non la retroilluminazione: il consumo del monitor non cambia.

Screenshot e condivisione dello schermo restano a luminosità normale (da Windows 10 versione 2004). Per includere l'oscuramento: `WBrightness.exe --capturable`.

## Compilare

Con l'SDK .NET installato:

```
dotnet build src -c Release
```

L'exe viene creato in `src\bin\Release\net48`. Le impostazioni sono in `HKCU\Software\WBrightness`.
