# LLM Memory

**Pamięć asystenta, którą można sprawdzić i poprawić.** Kilku klientów MCP może korzystać ze wspólnych notatek projektu. Zapisujesz decyzję, odnajdujesz jej dokładne brzmienie i sprawdzasz, czy cytat nadal pochodzi z aktualnej notatki.

[English](README.md) · [Uruchomienie serwera](docs/GETTING-STARTED.md) · [Integracja MCP](docs/MCP-INTEGRATION.md) · [Windows](#wyszukiwanie-w-windows) · [Metoda i wyniki](docs/EVIDENCE.md)

![Przykład zmiany miejsca odpłynięcia nocnego promu](docs/images/harbor-demo.png)

## Wypróbuj bez klucza API

W fikcyjnym porcie pasażerowie nocnego promu mają przejść z przystani 4 na 12. Wcześniejszy komunikat zostaje w historii. Sprawdź, co dostaje asystent po zmianie i ile tekstu mieści się w 320 bajtach.

**[Pobierz interaktywne demo HTML](https://github.com/DamianTarnowski/llm-memory/releases/download/v2.0.0/llm-memory-demo.html)** i otwórz plik w przeglądarce. Nie wymaga instalacji ani połączenia z siecią. Możesz przejrzeć 98 wyników wyliczonych przez kod C# dla dwóch dat i 49 limitów rozmiaru.

Do uruchomienia projektu ze źródeł wystarczy [SDK .NET 11](https://dotnet.microsoft.com/download/dotnet/11.0). Pierwsze uruchomienie pobiera zależności z NuGet. Sam przykład działa bez modelu i bazy danych.

```sh
git clone https://github.com/DamianTarnowski/llm-memory.git
cd llm-memory
dotnet run --project src/Memory.Cli -- demo
dotnet run --project src/Memory.Web --launch-profile http
```

Otwórz [wersję w przeglądarce](http://localhost:5097/demo), wybierz datę i zmień limit bajtów. W pełnym tekście zobaczysz podświetlony cytat. Ten sam kod dobiera fragmenty na serwerze.

## Korzystanie z własnych danych

Po [konfiguracji PostgreSQL](docs/GETTING-STARTED.md) możesz zaimportować notatki i korzystać z `recall_evidence` bez modelu. Narzędzie zwraca tekst, identyfikator notatki i pozycje w oryginale. `verify_memory_quote` po wycofaniu notatki przestaje potwierdzać dawny cytat. Potwierdzenie zgodności tekstu nie rozstrzyga, czy wniosek jest prawdziwy.

- Z [badań DREAMS](docs/EVIDENCE.md) pochodzi zasada, żeby zachować trafiony fragment przed dodaniem kontekstu. Publiczny przykład zawiera także przypadki, w których ta metoda przegrywa.
- [Ziarno](docs/ZIARNO.md) pozwala rozdzielić zadania modeli, na przykład ekstrakcję, porządkowanie wyników i podsumowania.
- [Kombajn](docs/KOMBAJN.md) sprawdza dodatkowo opublikowaną aplikację w odizolowanym środowisku testowym. Do budowy z publicznego repozytorium wystarcza NuGet.
- [Procedury](docs/SKILLS.md) mają historię wersji. Tryby `Suggest` i `AutoExecute` wybierasz dla swojego konta w danym projekcie. Ostatnią publikację można cofnąć.

## Wyszukiwanie w Windows

W [WPFLLM 2.0](https://github.com/DamianTarnowski/WPFLLM/blob/main/README.pl.md) otwórz **Źródła**, wybierz **LLM Memory** i przejdź do **Ustawień połączenia**. Podaj adres API i zwykły klucz projektu. Jeśli korzystasz z [przykładu serwera](docs/GETTING-STARTED.md#5-recall-your-first-note), wyszukaj `night ferry`. W aktualnej notatce pasażerowie mają wejść na prom przy przystani 12.

Podgląd sprawdza cytat na serwerze i pokazuje go w kontekście. **Wstaw do czatu** ponawia sprawdzenie i dodaje tekst do szkicu. Samo odczytanie notatki i przygotowanie szkicu nie wywołuje modelu.

[Jak wnieść zmiany](CONTRIBUTING.md) · [Prywatność](docs/PRIVACY.md) · [Licencja MIT](LICENSE)
