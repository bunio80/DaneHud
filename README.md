# Grid HUD & Logistics

**Your grid's data right on the HUD, plus inventory logistics: sorting, refineries and autocrafting.**
The HUD windows need no LCDs or scripts. Logistics runs inside the plugin, and an optional small PB script keeps refineries working 24/7.
A [Pulsar](https://github.com/SpaceGT/Pulsar) plugin for Space Engineers (Legacy).

**Start:** after enabling it, sit in a cockpit and type **`/data`** in chat to add windows and switch on Logistics. See [How to use](#how-to-use) · [Jak używać](#jak-używać).

[English](#english) · [Polski](#polski)

![HUD](docs/img/hud_main.png)

---

## English

### What it does

Grid HUD & Logistics shows windows with live data about the grid you are sitting in. They are drawn directly
on the HUD, so you don't need LCD panels, a script or a mod for them. It has two parts: **HUD windows** and **Logistics**.

### 1. HUD windows

This part replaces Automatic LCDs 2 + HudLcd.

**Windows**
- Any number of windows. You set position, size, background, colours and text style for each one.
  Text styles: normal, bold, extra bold, outline and shadow.
- **Window placement with a live view:** while you move or resize a window, the game, its HUD and your
  other windows stay visible.
- **Windows grow downward:** the top edge stays where you put it, so a window that gets longer or shorter never moves your layout.
- **Per-grid profiles.** Your base, your miner and your ship each get their own windows. The right set appears
  when you sit down. You can also edit the settings of another grid you have a link to.
- **Data from another grid:** a window can show a different grid, for example a second base. As in the terminal, you need an
  antenna link to that grid or must stand next to it (about 15 m), and it must have a block that is yours or shared with you.
  Without that, the window shows "no antenna link".
- **Named templates** of window sets, which you can load into any grid.
- **Keyboard shortcuts** for showing or hiding the windows and for opening the menu.
- Polish and English.

**Elements from Automatic LCDs 2**

Most elements work like the well-known Automatic LCDs 2 commands, with the same block filters
(text in the name, `G:group`, `Type:kind`, `*`):
text and headers, inventory lists with bars and minimums, cargo fill, H2/O2 tanks, power and battery time,
power sources, jump drive and battery charge, oxygen, block contents (ammo, uranium, ice), power used,
working blocks, block counts, damage, docked grids, assembler queue, ship data (speed, altitude, gravity, mass),
clock, distance to a GPS, any terminal property, `Details` and Custom Data of any block, and the text of any LCD.
`Details` can pick lines by text, for example a shield's `CapHp:`.

**Our own elements**
- **Production calculator.** Takes what autocrafting is missing (limit minus stock) and works out:
  - how many ingots of each kind it needs. Components made from other components are broken down
    all the way to ingots, and the server's assembler efficiency is included;
  - how many of those ingots are **missing** after the ingots already in the base;
  - how much **ore** you must refine for the missing ingots;
  - how long your refineries need for it, all refineries that can refine that ore working together,
    with their speed and yield modules, plus the total time.

  A red row means there isn't enough of that ore in the base. You can count every missing item or only the ones
  you name, for example `Steel, Thruster`. The list comes from the plugin's autocrafting limits or from an
  autocrafting LCD of an inventory script.
- **Refinery calculator.** For each refinery type (modded and tiered ones too) it shows how many ingots
  you get from a chosen amount of ore and how long it takes, for one refinery and for all of that type
  together, including speed and yield modules. It can also use the ore you have in the base and add up the total time.
  You pick the refinery types, ores and columns with checkboxes, and one column can show the output per hour.
  If the server gives refineries a bonus, the PB script measures it, or you type it in.
- **Refineries in one line:** how many refineries, how long until they finish, and the ores in the order they are refined.
- **Autocrafting on the HUD:** stock and limit of every item (from the plugin's limits or from an inventory script's LCD).
  It shows only items your assemblers can make, can show only what is missing, and can be split across windows.
- **Logistics status:** what Logistics is doing, its last moves and warnings: an assembler queue that is stuck
  (with the ingots it is waiting for), and blocks without a conveyor link (shown as `from » to`).
- **Logistics light:** one line that says whether Logistics is on. It is also shown while you stand near the base.
- **Power vs. thrusters and weapons:** power output against what ion and atmospheric thrusters and WeaponCore weapons draw.
- **Hydrogen balance:** H2 production against what hydrogen thrusters burn.
- **Thrust:** thrust, acceleration and lift in every direction for the current mass.

All amounts use the same units as the item lists (`13.3 k`, `1.2 M`).

#### The calculators in the game

![Calculators on the HUD](docs/img/hud_calculators.png)

**Production calculator**

![Production calculator](docs/img/calc_production.png)

- **Top lines:** each item autocrafting still has to make: stock / limit and how many are missing (`460 / 500 -40`).
- **Ingot / Needed:** the ingots all those missing items need, broken down to ingots.
- **Missing:** what is left after the ingots already in the base. `0` means you have enough.
- **Ore / Time:** the ore to refine for the missing ingots and how long your refineries take for it.
  Here cobalt is short by 1.9 k ingots, which is 5.9 k ore and about 3 minutes. The row is red because
  the base has less cobalt ore than that.
- **Total:** the refinery time for everything that is missing.
- **Assemblers x3:** the server's assembler efficiency. It is already included, so fewer ingots are needed.

**Refinery calculator**

![Refinery calculator](docs/img/calc_refinery.png)

- **Header:** the refinery type, its speed with modules and the server multiplier (`x14.83`) and its yield (`105%`).
- **Ore in base:** each ore and how much of it the base holds. You can also pick a fixed amount instead,
  from 1 to 1 M.
- **1x / time:** the ingots and the time for one refinery.
- **6x / time:** the same for all 6 refineries of that type working together.
- **Total:** how long it takes to refine all of that ore.

### 2. Logistics

This part takes over the work of a typical inventory script. It runs inside the plugin while you sit in the grid.
If you set a range, it also runs while you are near the grid (off by default). Farther than about 15 m from it you also need
an antenna link, because without one the server rejects every transfer.
- **Sorting** into containers named `Ores`, `Ingots`, `Components`, `Tools`, `Ammo`, `Bottles` or `Food`.
  `Food` takes meals, ingredients, seeds, medkits and powerkits. Ingredients inside a food processor stay there.
  It also empties assembler outputs, cockpits, connectors and idle assemblers.
- **Fill level** in the names of sorted and special containers, for example `Ores (73.4%)`.
- **Special containers:** `Special` in the name of any block with an inventory, also on docked ships
  and bases that the two docking options include.
  Custom Data always holds the full item list (mods too), where you type the wanted amounts.
- **Refineries:** your ore order comes first, picked from a list of every ore in the game, mods included.
  Ore is split by refinery speed, so they finish together. A full refinery makes room for the ore that matters.
- **Ice** goes into H2/O2 generators, and **bottles** are refilled in tanks or generators.
- **Uranium:** every reactor is topped up to at least the amount you set. When `Ingots` runs out, reactors with more
  share it with those that are short.
- **Ammo** goes into turrets and guns (WeaponCore blocks too), up to the fill level you set.
- **Docked ships** are unloaded into the base containers, and their reactors, generators and weapons
  are refuelled and rearmed. Put `[No Sorting]` or `[No IIM]` in a connector's or grid's name to skip a ship.
  The option "also as storage" (off by default) makes docked grids part of the base: their containers with a keyword
  such as `Ores` take items once the base's own containers are full, and their assemblers get autocrafting jobs.
- **Several bases:** mark a base as secondary to a main one. While a connector joins them, only the main base's
  Logistics runs, so the two don't pull items back and forth.
- **Autocrafting** by limits:
  - The missing amount is split evenly across the assemblers that can build the item.
  - If a queue holds less than you need, for example after you raise a limit, the rest is added to it.
  - Empty assemblers take over part of a longer queue, and priority items are always built first.
  - It can learn new items: put `!learn` in an assembler's name.
  - Any item can be hidden from the HUD while its limit still works.
- **Refineries and reactors 24/7 (optional):** one click installs a programmable block script (about 35,000 characters).
  It runs on the server while you are away, even on another Nexus server:
  - It refills a refinery when its input drops below the level you set (50% by default), following your ore order.
  - **Ore orders:** set how much of an ore to refine, or how many ingots to make. The production calculator can fill in
    what is missing. The refineries work down the list, and the ore window shows the progress.
  - It keeps the exact amount of uranium in the base reactors.
  - It spreads its work over many short runs. For servers with a PB time limit you can slow it down further.

  The plugin updates the script by itself.

The keywords and Custom Data formats are the same as those used by popular inventory scripts, so an existing
base works without renaming anything.

### Screenshots

| | |
|---|---|
| ![Main menu](docs/img/menu_main.png) | ![Logistics](docs/img/menu_logistics.png) |
| ![Autocrafting limits](docs/img/menu_limits.png) | ![Ore order](docs/img/menu_ore_order.png) |
| ![Window position and size](docs/img/menu_layout.png) | ![Window templates](docs/img/menu_templates.png) |

**Per-grid profile:** a mining ship gets its own small set of windows (clock, iron ore, power against thrusters).
It appears by itself when you sit in the miner, while the base keeps its large set.

![Mining ship profile](docs/img/hud_miner_profile.png)

### How to use

1. Enable **Grid HUD & Logistics** in Pulsar and start the game.
2. Sit in a cockpit or seat of your grid and type **`/data`** in chat.
3. Pick the grid's profile, then add windows and elements.
4. For logistics, press **Logistics** and enable it for that grid.

Chat commands: `/data` opens the settings, `/data hide` and `/data show` hide or show all windows,
and `/data pl` and `/data en` switch the language.

### How it works

- Logistics runs **while you sit in the grid**, or near it, within the range you set and with an antenna link. It moves items the way a player does in the terminal. The server
  still checks ownership and conveyor connections, and blocks without a conveyor link are listed on the HUD.
- If another inventory script (PB) is running on the grid, Logistics waits and shows a warning, so the two don't fight.
- Without the PB script, Logistics never turns off a block's conveyor setting: refineries and reactors keep pulling by themselves, also when you leave, crash or lose the connection. Versions up to v32 could leave that setting off. Logistics turns it back on once per session, the next time you sit in that grid.
- The PB script does turn it off for the base refineries and reactors, because it feeds them itself. If you remove the script, sit in the grid once with Logistics on, or turn the setting back on by hand.
- Logistics only touches blocks you can access in the terminal.
- Settings are stored in `Plugins\DaneHud.xml` in the game's data folder (by default `%AppData%\SpaceEngineers`).

### Credits

- **Automatic LCDs 2** by MMaster: most HUD elements follow its commands and block filters. How `Details` picks lines
  is modelled on that script.
- **Isy's Inventory Manager** by Isy: the container keywords, the special container format, and the sorting, refinery,
  uranium and autocrafting rules are modelled on that script. We studied how it works and rewrote those parts in C#
  for a plugin, so some of the logic closely follows the original.
  Isy's Inventory Manager is © Isy, all rights reserved.

We asked both authors for permission. Their answers from 29 December 2026:

> **MMaster:** "Hi. No worries. I'm happy you liked the script and that it could be an inspiration for your work. I took a quick
> look at the code and while some parts are visibly having automatic LCDs code signature you obviously did all of the code yourself
> and not just copied the script. The "ask for permission" part is mostly there so people don't just publish my script themselves
> while they changed only few lines in it and claim it is theirs. That's definitely not your case"

> **Isy:** "Hey there.. Seems like a pretty ambitious project, but I'm fine with the credits. One thing, you should be aware of is,
> that the script is pretty outdated and has some issues, for example the food stuff is ignored... You should add your own touch,
> to fix my neglect"

Thank you to both authors. Grid HUD & Logistics is a separate project and is not affiliated with either of them.

### License

MIT, see [LICENSE](LICENSE).

---

## Polski

### Co robi

Grid HUD & Logistics pokazuje na HUD okna z danymi grida, w którym siedzisz. Okna są rysowane prosto na HUD,
więc nie potrzebujesz do nich paneli LCD, skryptu ani moda. Plugin ma dwie części: **okna na HUD** i **Logistykę**.

### 1. Okna na HUD

Ta część zastępuje Automatic LCDs 2 + HudLcd.

**Okna**
- Dowolna liczba okien. Każdemu ustawiasz położenie, rozmiar, tło, kolory i styl tekstu.
  Style tekstu: zwykły, pogrubiony, bardzo gruby, obrys i cień.
- **Ustawianie okna z podglądem:** gdy przesuwasz albo zmieniasz rozmiar okna, widać grę, jej HUD i pozostałe okna.
- **Okna rosną w dół:** górna krawędź zostaje tam, gdzie ją ustawisz, więc okno, które się wydłuża albo skraca, nie psuje ułożenia.
- **Profile gridów.** Baza, koparka i statek mają osobne okna. Właściwy zestaw pojawia się, gdy siadasz.
  Możesz też zmieniać ustawienia innego grida, z którym masz połączenie.
- **Dane z innego grida:** okno może pokazywać inny grid, np. drugą bazę. Tak jak w terminalu, potrzebujesz połączenia
  antenowego z tym gridem albo musisz stać przy nim (ok. 15 m), a na gridzie musi być blok Twój albo Ci udostępniony.
  Bez tego okno pokazuje „brak połączenia antenowego”.
- **Nazwane szablony** zestawów okien, które wczytasz do dowolnego grida.
- **Skróty klawiszowe** do chowania i pokazywania okien oraz otwierania menu.
- Język polski i angielski.

**Elementy z Automatic LCDs 2**

Większość elementów działa jak znane polecenia Automatic LCDs 2, z tymi samymi filtrami bloków
(tekst w nazwie, `G:grupa`, `Typ:rodzaj`, `*`):
tekst i nagłówki, listy przedmiotów z paskami i minimum, zapełnienie ładowni, zbiorniki H2/O2, prąd i czas baterii,
źródła prądu, naładowanie napędów skokowych i baterii, tlen, zawartość bloków (amunicja, uran, lód), pobór prądu,
stan bloków, liczba bloków, uszkodzenia, zadokowane gridy, kolejka montażowni, dane statku (prędkość, wysokość,
grawitacja, masa), zegar, odległość do punktu GPS, dowolna opcja z terminala, `Details` i Custom Data dowolnego bloku
oraz tekst dowolnego LCD. `Details` potrafi wybrać linie po tekście, np. `CapHp:` tarczy.

**Nasze własne elementy**
- **Kalkulator produkcji.** Bierze to, czego brakuje w autocraftingu (limit minus stan), i liczy:
  - ile sztabek każdego rodzaju trzeba. Części robione z innych części rozpisuje aż do sztabek,
    z uwzględnieniem mnożnika montażowni serwera;
  - ilu z tych sztabek **brakuje** po odjęciu sztabek, które już są w bazie;
  - ile **rudy** trzeba przetopić na brakujące sztabki;
  - ile czasu zajmie to Twoim rafineriom: wszystkim, które przerabiają tę rudę, razem, z ich modułami
    prędkości i uzysku, plus łączny czas.

  Czerwony wiersz oznacza, że tej rudy jest w bazie za mało. Możesz liczyć wszystkie braki albo tylko wybrane
  przedmioty, np. `Steel, Thruster`. Lista pochodzi z limitów autocraftingu w pluginie albo z LCD autocraftingu
  skryptu magazynowego.
- **Kalkulator rafinerii.** Dla każdego rodzaju rafinerii (także z modów i tierów) pokazuje, ile sztabek
  wyjdzie z wybranej ilości rudy i w jakim czasie, dla jednej rafinerii i dla wszystkich tego rodzaju razem,
  z modułami prędkości i uzysku. Może też policzyć rudę, którą masz w bazie, i podać łączny czas.
  Rodzaje rafinerii, rudy i kolumny wybierasz checkboxami, a jedna z kolumn może pokazywać wydajność na godzinę.
  Jeśli serwer daje rafineriom bonus, zmierzy go skrypt PB albo wpiszesz go ręcznie.
- **Rafinerie w jednej linii:** ile rafinerii, ile czasu do końca i rudy w kolejności przetapiania.
- **Jak czytać kalkulatory** (zrzuty są w części angielskiej, „The calculators in the game”):
  - kalkulator produkcji: górne linie to przedmioty z autocraftingu (stan / limit, brak). Dalej Ingot = sztabka,
    Needed = ile potrzeba, Missing = ile brakuje po odjęciu sztabek z bazy, Ore = ile rudy przetopić,
    Time = czas w rafineriach. Czerwony wiersz oznacza, że rudy jest za mało. „Assemblers x3” to mnożnik
    montażowni serwera, już uwzględniony;
  - kalkulator rafinerii: nagłówek to rodzaj rafinerii, prędkość z modułami (`x14.83`) i uzysk (`105%`).
    Kolumny „1x / time” to sztabki i czas dla jednej rafinerii, a „6x / time” dla wszystkich sześciu razem.
    Total to czas przerobienia całej rudy.
- **Autocrafting na HUD:** stan i limit każdego przedmiotu (z limitów pluginu albo z LCD skryptu magazynowego).
  Pokazuje tylko to, co potrafią zrobić Twoje montażownie, może pokazywać same braki i dzielić listę na kilka okien.
- **Stan Logistyki:** co robi Logistyka, ostatnie ruchy i ostrzeżenia: kolejka montażowni, która stoi
  (z brakującymi sztabkami), i bloki bez połączenia konwejerem (w postaci `skąd » dokąd`).
- **Wskaźnik Logistyki:** jedna linia z informacją, czy Logistyka działa. Widać ją też, gdy stoisz blisko bazy.
- **Prąd kontra silniki i działa:** produkcja prądu wobec poboru silników jonowych i atmosferycznych oraz broni WeaponCore.
- **Bilans wodoru:** produkcja H2 wobec zużycia silników wodorowych.
- **Ciąg:** ciąg, przyspieszenie i udźwig w każdą stronę przy obecnej masie.

Wszystkie ilości są w tych samych jednostkach co listy przedmiotów (`13.3 k`, `1.2 M`).

### 2. Logistyka

Ta część przejmuje pracę typowego skryptu magazynowego. Działa w pluginie, gdy siedzisz w gridzie.
Po ustawieniu zasięgu działa też, gdy jesteś w pobliżu grida (domyślnie wyłączone). Dalej niż ok. 15 m od niego potrzebne jest
też połączenie antenowe, bo bez niego serwer odrzuca każde przeniesienie.
- **Sortowanie** do kontenerów z nazwą `Ores`, `Ingots`, `Components`, `Tools`, `Ammo`, `Bottles` albo `Food`.
  Do `Food` trafiają posiłki, składniki, nasiona, apteczki i powerkity. Składniki w kuchni (Food Processor) zostają na miejscu.
  Opróżnia też wyjścia montażowni, kokpity, konektory i stojące montażownie.
- **Zapełnienie w nazwach** kontenerów sortowanych i specjalnych, np. `Ores (73.4%)`.
- **Kontenery specjalne:** `Special` w nazwie dowolnego bloku z ładownią, także na zadokowanych statkach
  i bazach, które obejmują dwie opcje dokowania.
  W Custom Data jest zawsze pełna lista przedmiotów (także z modów), przy których wpisujesz chciane ilości.
- **Rafinerie:** najpierw rudy w Twojej kolejności, wybranej z listy wszystkich rud w grze (także z modów).
  Ruda jest dzielona według prędkości rafinerii, żeby kończyły razem. Pełna rafineria robi miejsce dla ważnej rudy.
- **Lód** trafia do generatorów H2/O2, a **butle** są napełniane w zbiornikach albo generatorach.
- **Uran:** każdy reaktor dostaje co najmniej ustawioną ilość. Gdy w `Ingots` zabraknie uranu, reaktory z większym
  zapasem dzielą się z tymi, którym brakuje.
- **Amunicja** trafia do wieżyczek i dział (także bloków WeaponCore) do ustawionego wypełnienia.
- **Zadokowane statki** są rozładowywane do kontenerów bazy, a ich reaktory, generatory i broń dostają paliwo,
  lód i amunicję. `[No Sorting]` albo `[No IIM]` w nazwie konektora lub grida wyklucza statek.
  Opcja „też jako magazyn” (domyślnie wyłączona) robi z zadokowanych gridów część bazy: ich kontenery ze słowem typu,
  np. `Ores`, przyjmują towar po zapełnieniu kontenerów bazy, a ich montażownie dostają zadania autocraftingu.
- **Kilka baz:** bazę możesz oznaczyć jako poboczną wobec głównej. Gdy łączy je konektor, działa tylko Logistyka
  głównej, więc bazy nie przerzucają przedmiotów tam i z powrotem.
- **Autocrafting** według limitów:
  - brakująca ilość jest dzielona po równo na montażownie, które umieją zrobić dany przedmiot;
  - gdy w kolejce jest za mało, np. po podniesieniu limitu, plugin dokłada resztę;
  - puste montażownie przejmują część dłuższej kolejki, a przedmioty z priorytetem zawsze idą pierwsze;
  - nauka nowych przedmiotów: wpisz `!learn` w nazwie montażowni;
  - każdy przedmiot można ukryć na HUD, a jego limit działa dalej.
- **Rafinerie i reaktory 24/7 (opcjonalnie):** jednym kliknięciem wgrywasz skrypt do bloku programowalnego
  (ok. 35 tys. znaków). Działa na serwerze, gdy Cię nie ma, także gdy jesteś na innym serwerze Nexus:
  - Dosypuje rudę rafinerii, gdy jej wejście spadnie poniżej ustawionego poziomu (domyślnie 50%), w Twojej kolejności rud.
  - **Zlecenia:** ustawiasz, ile rudy przetopić albo ile sztabek zrobić. Braki może wpisać kalkulator produkcji.
    Rafinerie idą w dół listy, a okno kolejności rud pokazuje postęp.
  - Trzyma dokładną ilość uranu w reaktorach bazy.
  - Rozkłada pracę na wiele krótkich przebiegów. Na serwerach z limitem czasu PB możesz go jeszcze spowolnić.

  Plugin sam aktualizuje skrypt.

Słowa w nazwach kontenerów i format Custom Data są takie same jak w popularnych skryptach magazynowych,
więc istniejąca baza działa bez zmiany nazw.

### Zrzuty ekranu

Są wyżej, w części angielskiej. Ostatni pokazuje profil koparki: własny, mały zestaw okien (zegar, ruda żelaza,
prąd kontra silniki), który pojawia się sam, gdy siadasz w koparce, a baza ma swój duży zestaw.

### Jak używać

1. Włącz **Grid HUD & Logistics** w Pulsarze i uruchom grę.
2. Usiądź w kokpicie albo fotelu swojego grida i wpisz na czacie **`/data`**.
3. Wybierz profil grida, potem dodaj okna i elementy.
4. Logistyka: przycisk **Logistyka**, a potem włącz ją dla tego grida.

Polecenia czatu: `/data` otwiera ustawienia, `/data ukryj` i `/data pokaz` chowają albo pokazują wszystkie okna,
a `/data pl` i `/data en` zmieniają język.

### Jak to działa

- Logistyka działa, **gdy siedzisz w gridzie** albo jesteś w pobliżu: w ustawionym zasięgu i z połączeniem antenowym. Przenosi przedmioty tak, jak gracz w terminalu. Serwer dalej
  sprawdza własność i połączenie konwejerem, a bloki bez połączenia są wypisane na HUD.
- Jeśli na gridzie działa inny skrypt magazynowy (PB), Logistyka czeka i pokazuje ostrzeżenie, żeby się nie kłóciły.
- Bez skryptu PB Logistyka nigdy nie wyłącza blokom konwejera: rafinerie i reaktory dalej pobierają same, także po wyjściu, crashu i zerwanym połączeniu. Wersje do v32 mogły zostawić to ustawienie wyłączone. Logistyka włącza je z powrotem raz na sesję, gdy usiądziesz w tym gridzie.
- Skrypt PB wyłącza je rafineriom i reaktorom bazy, bo sam je zaopatruje. Gdy go usuniesz, usiądź raz w gridzie z włączoną Logistyką albo włącz ustawienie ręcznie.
- Logistyka rusza tylko bloki, do których masz dostęp w terminalu.
- Ustawienia są zapisane w `Plugins\DaneHud.xml` w folderze danych gry (domyślnie `%AppData%\SpaceEngineers`).

### Podziękowania

- **Automatic LCDs 2** (autor: MMaster): większość elementów HUD działa według jego poleceń i filtrów bloków.
  Wybieranie linii w `Details` jest wzorowane na tym skrypcie.
- **Isy's Inventory Manager** (autor: Isy): słowa w nazwach kontenerów, format kontenerów specjalnych oraz zasady
  sortowania, rafinerii, uranu i autocraftingu są wzorowane na tym skrypcie. Sprawdziliśmy, jak działa, i napisaliśmy
  te części od nowa w C# dla pluginu, więc część logiki jest bardzo podobna do oryginału.
  Isy's Inventory Manager: © Isy, wszelkie prawa zastrzeżone.

Zapytaliśmy obu autorów o zgodę i obaj się zgodzili. Ich odpowiedzi z 29 grudnia 2026 są w części angielskiej.

Dziękujemy obu autorom. Grid HUD & Logistics to osobny projekt, niezwiązany z żadnym z nich.

### Licencja

MIT, zobacz [LICENSE](LICENSE).
