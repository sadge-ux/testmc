# gmod2sbox — konwerter addonów Garry's Mod do s&box

## Pobieranie .exe z GitHuba
- Każdy push na `main` buduje program: zakładka **Actions** → ostatni przebieg → **Artifacts** → `gmod2sbox`.
- Wydanie z plikiem do pobrania: utwórz tag zaczynający się od `v` (np. `v1.0`) — `.exe` pojawi się w **Releases**.

## Uruchomienie
**Chcesz .exe?** Kliknij raz `zbuduj_exe.bat` (potrzebny internet). Powstanie `gmod2sbox.exe`, który działa samodzielnie.

Potrzebny Python 3.9+ (Windows: z zaznaczonym "Add to PATH").
- Okienko: kliknij `start.bat`, wybierz addon (folder albo .gma), folder projektu s&box i opcjonalnie folder GarrysMod.
- Konsola: `python -m gmod2sbox MÓJ_ADDON MÓJ_PROJEKT --gmod "C:\Program Files (x86)\Steam\steamapps\common\GarrysMod"`

Przydatne opcje: `--extra` (addon z zależnościami, np. baza broni), `--only nazwa`, `--no-anims`, `--flip-normals`.

## Co powstaje w projekcie
- `Assets/gmod/<addon>/models` — .vmdl + .dmx (mesh, kości, animacje, kolizje, attachmenty, skiny, bodygroupy)
- `.../materials` — .vmat + .png
- `.../sounds` — .sound + .wav/.mp3
- `.../weapons` — prefab broni, viewmodel i worldmodel
- `Code/GmodPort` — `GmodWeapon.cs` (wspólna baza) i po jednym pliku na broń
- `gmod2sbox_<addon>.log` — czego brakowało

## Jak sprawdzić w s&box
1. Otwórz projekt, poczekaj aż asset system skompiluje pliki.
2. Otwórz jeden .vmdl w ModelDoc (wygląd, animacje, kolizje).
3. Przeciągnij `weapons/<broń>.prefab` na scenę z graczem (PlayerController + inventory).

## Playermodele
Modele ze szkieletem ValveBiped są wykrywane same. Lista: `Assets/gmod/<addon>/playermodels.txt`.
Na obiekcie gracza (z PlayerController) dodaj komponent **GMod Playermodel** i ustaw pole `Model` na wybrany .vmdl.
Model z GMod porusza się tak jak postać s&box; hitboxy i kolizje zostają z postaci s&box.
Po śmierci: jeśli tworzysz ragdoll postaci s&box, ustaw jego renderer jako `Source`.

## Ręce w viewmodelach c_
Dodawane automatycznie. Kolejność: `--hands`, `AddValidHands` z addonu, `c_arms_citizen` z gry (wymaga `--gmod`).

## Ograniczenia
- Logika Lua (własne PrimaryAttack, SCP-owe zdolności, HUD, net) NIE jest tłumaczona. Trafia jako komentarz do pliku .cs.
  Przenoszone są: nazwa, slot, hold type, amunicja, obrażenia, szybkostrzelność, spread, recoil, dźwięki, animacje.
- Ręce z HL2/CS:S to assety Valve — do gry publikowanej na s&box użyj własnych.
- Worldmodel jest przypinany do kości `hold_r`; pozycję w dłoni trzeba zwykle poprawić w prefabie `_wm`.
- Pomijane: flexy (mimika), jigglebones, stawy ragdolli, animacje addytywne i z `$includemodel`, LOD-y, .ogg.
- Materiały to przybliżenie (kolor, normalna, szorstkość z phong, przezroczystość, selfillum).
- Konwertuj tylko treści, do których masz prawa. Assety z HL2/CS:S nie wolno publikować w grze na s&box bez zgody właściciela.
