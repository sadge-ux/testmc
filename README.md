# OverMap (NeoForge 1.21.1)

Serwerowy mod z mapą overworlda w przeglądarce (styl squaremap). Domyślnie: http://IP:25566/

## Budowanie
Wymagane: JDK 21 + Gradle 8.10+ (albo skopiuj `gradlew`, `gradle/` z oficjalnego MDK 1.21.1).

    gradle build

Gotowy plik: `build/libs/overmap-1.0.0.jar` -> do folderu `mods/` serwera.
Wersje są w `gradle.properties` (minecraft_version, neo_version).

## Użycie
1. Uruchom serwer raz - powstanie `config/overmap-common.toml` (port, odświeżanie itd.).
2. `/overmap fullrender` - renderuje wszystkie istniejące regiony świata.
   `/overmap render [promień]` - kwadrat wokół Ciebie (domyślnie 500).
   `/overmap status`, `/overmap cancel`. Wymagany poziom OP 2.
3. Otwórz port 25566 (TCP) w firewallu/hostingu i wejdź na http://IP:25566/.

Kafelki leżą w `overmap/tiles/` obok folderu `mods/`.
Mod niczego nie generuje - renderuje tylko chunki, które już istnieją na dysku.
