<p align="center"><img src="Docs/logo.png" width="128" alt="Logo Rewired"></p>

<h1 align="center">Rewired</h1>

<p align="center">
<b>Zbuduj komputer z bramek NAND. A potem zagraj na nim w Snake'a.</b><br>
Darmowy symulator układów logicznych o otwartym kodzie: Windows, Linux, Android i przeglądarka.
</p>

<p align="center">
<a href="https://github.com/patyczak232323/Rewired/releases/latest"><img src="https://img.shields.io/github/v/release/patyczak232323/Rewired?label=wydanie&color=f5c518" alt="Najnowsze wydanie"></a>
<a href="https://github.com/patyczak232323/Rewired/releases"><img src="https://img.shields.io/github/downloads/patyczak232323/Rewired/total?label=pobrania&color=3b82f6" alt="Pobrania"></a>
<a href="LICENSE"><img src="https://img.shields.io/github/license/patyczak232323/Rewired?label=licencja&color=22c55e" alt="Licencja MIT"></a>
</p>

<p align="center">
<a href="https://patyczak232323.github.io/Rewired/play/"><b>▶ Zagraj w przeglądarce</b></a> ·
<a href="https://github.com/patyczak232323/Rewired/releases/latest"><b>Pobierz</b></a> ·
<a href="https://patyczak232323.github.io/Rewired/pl/">Strona</a> ·
<a href="README.md">English</a>
</p>

<p align="center"><img src="Docs/images/next/editor-pl.png" alt="Rewired po polsku z otwartym projektem Snake" width="900"></p>

W Rewired zaczynasz od jednej bramki NAND, łączysz bramki we własne układy, z nich składasz większe układy i tak dalej, aż powstaną rejestry, pamięć RAM i działający procesor. Przykładowe projekty to prawdziwe komputery zbudowane w ten sposób: każdą część możesz otworzyć i zajrzeć do środka, aż do pojedynczych bramek.

**Wszystko jest symulowane od bramek NAND w górę.** Nie ma ukrytych modeli zachowania: procesor w Rewired to ten sam układ, który połączyłbyś ręcznie. Silnik jest po prostu na tyle szybki, że tego nie czuć.

## Co potrafi

- 🔩 **Prawdziwy sprzęt aż do samego dołu.** Każdy układ, od sumatora po cały procesor, składa się z bramek NAND i układów z nich zbudowanych. Przyspieszenia nigdy nie podmieniają układu na skrót, który działa inaczej; testy porównują je z silnikiem bramkowym.
- ⚡ **Szybki przy dużych układach.** Deterministyczny silnik zdarzeniowy, z układami kompilowanymi w locie (JIT) i zapamiętanymi w tablicach, uruchamia 8-bitowe procesory z prędkością tysięcy taktów zegara na sekundę. [Jak to działa (po angielsku)](Docs/how-it-works.md).
- 🎮 **Albo na karcie graficznej (eksperymentalnie).** Przez Vulkan, na kartach NVIDIA, AMD i Intel, bez instalowania czegokolwiek: Ustawienia > Symulacja. Dalej liczy każdą bramkę; tryb AUTO sam mierzy, co jest szybsze dla Twojego układu.
- 🎯 **Zawsze ten sam wynik.** Wszystkie bramki w kroku przełączają się jednocześnie, więc wynik nie zależy od kolejności liczenia bramek.
- 📝 **Układy opisane tekstem.** RHDL, mały język opisu sprzętu, zamienia kilka linijek w zwykły układ, który można otworzyć i edytować.
- 🕹️ **Ekran, klawisze i dźwięk.** Kolorowy ekran 64×64, klawiatura i brzęczyk: wystarczy, żeby pisać gry na własnoręcznie zbudowany sprzęt.
- 🐞 **Narzędzia do szukania błędów.** Tablice prawdy, pułapki na pinach, przebiegi czasowe, powtórki i diagnostyka układów, które się nie stabilizują.
- 📤 **Eksport** do Veriloga, SVG i PNG.
- 📱 **Działa wszędzie.** Windows, Linux, Android (z obsługą dotykiem i klawiszami na ekranie) i każda nowoczesna przeglądarka.

## Pobieranie

| Platforma | Plik |
| --- | --- |
| 🌐 Przeglądarka | **[Zagraj teraz](https://patyczak232323.github.io/Rewired/play/)**, bez instalacji |
| 🪟 Windows | [`DLSRewired-Windows-x64.zip`](https://github.com/patyczak232323/Rewired/releases/latest/download/DLSRewired-Windows-x64.zip) |
| 🐧 Linux | [`DLSRewired-Linux-x86_64.zip`](https://github.com/patyczak232323/Rewired/releases/latest/download/DLSRewired-Linux-x86_64.zip) |
| 🤖 Android | [`DLSRewired-Android-arm64.apk`](https://github.com/patyczak232323/Rewired/releases/latest/download/DLSRewired-Android-arm64.apk) (eksperymentalnie) |

Na Linuksie najpierw nadaj prawo uruchamiania: `chmod +x DLSRewired && ./DLSRewired`.

Aplikacja sama sprawdza nowe wersje i potrafi się zaktualizować na Windowsie, Linuksie i Androidzie. Można to wyłączyć w ustawieniach.

## Komputery do rozebrania

Przy pierwszym uruchomieniu Rewired instaluje cztery przykładowe projekty. Każdy z nich to bramki NAND aż do samego dołu.

| Projekt | Co to jest |
| --- | --- |
| **Snake** | Procesor PIX6 rysujący na ekranie 64×64. Uruchom i steruj klawiszami W A S D. |
| **PIX8** | 8-bitowy komputer budowany część po części: ALU ze sprzętowym mnożeniem, 8 rejestrów, RAM, stos, podprogramy, ekran, klawisze i dźwięk. Obraca sześcian 3D, którym kręcisz klawiszami W A S D. |
| **CPU8** | 8-bitowy procesor jednotaktowy z własną pamięcią ROM i RAM. |
| **Core8** | 8-bitowy rdzeń procesora. |

## Co dalej

Nad tym trwa teraz praca, jeszcze nie ma tego w wydaniu:

- **Nowy wygląd** edytora i ekranu projektów oraz **polska wersja językowa** (zrzut na górze).
- **Układ PORT**: połączenie układu z prawdziwymi programami na komputerze przez TCP.
- **Program z pliku**: ROM wczytywany z dysku i odświeżany po zmianie pliku.
- **Szybsze duże układy**: grupy podobnych bramek NAND liczone obok siebie, nadal na poziomie bramek.
- **Eksperymentalny silnik na GPU** do włączenia w ustawieniach.
- **Nowe przykłady zbudowane ręcznie**: Basics, Clock i Computer, na którym działa Snake.

<p align="center"><img src="Docs/images/next/port-pl.png" alt="Układ PORT czekający na połączenie przez TCP" width="700"></p>

## Pomoc w rozwoju

Zgłoszenia błędów, układy, które psują symulator, przykładowe projekty i pull requesty są mile widziane. Jak zbudować Rewired, uruchomić testy silnika bez Unity i wysłać zmianę: [CONTRIBUTING.md](CONTRIBUTING.md) (po angielsku). Zgłoszenia możesz pisać po polsku.

## Podziękowania i licencja

Rewired to fork [Digital Logic Sim](https://github.com/SebLague/Digital-Logic-Sim) Sebastiana Lague'a. Wielkie dzięki dla [Sebastiana](https://github.com/SebLague) za ten projekt.

Licencja MIT, zobacz [LICENSE](LICENSE).

<p align="center"><sub>Jeśli Rewired Ci się podoba, ⭐ pomaga innym go znaleźć.</sub></p>
