<p align="center">
  <img src="docs/img/hero.png" alt="Балакун: головне вікно програми з казкою, голосами й музикою тлом" width="100%">
</p>

<p align="center">
  <a href="https://github.com/sliusardev/balakun/releases/latest"><img src="https://img.shields.io/github/v/release/sliusardev/balakun?label=%D0%B7%D0%B0%D0%B2%D0%B0%D0%BD%D1%82%D0%B0%D0%B6%D0%B8%D1%82%D0%B8&color=5B3FD6&style=for-the-badge" alt="Завантажити останню версію"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-5B3FD6?style=for-the-badge" alt="Windows 10 і 11">
  <a href="LICENSE"><img src="https://img.shields.io/badge/MIT-license-5B3FD6?style=for-the-badge" alt="Ліцензія MIT"></a>
  <a href="https://github.com/sliusardev/balakun/actions/workflows/tests.yml"><img src="https://img.shields.io/github/actions/workflow/status/sliusardev/balakun/tests.yml?branch=main&label=%D1%82%D0%B5%D1%81%D1%82%D0%B8&color=5B3FD6&style=for-the-badge" alt="Стан тестів"></a>
</p>

**Балакун** перетворює український текст на мовлення: казку на ніч, урок, подкаст або цілу книжку. Сам ставить наголоси, читає різними голосами й зберігає запис у MP3 чи WAV.

Програма безкоштовна й працює на вашому комп'ютері. Не потрібні ні реєстрація, ні ключі, ні хмара. Інтернет потрібен лише один раз, щоб завантажити модель голосу. Ваші тексти нікуди не надсилаються.

🎧 **[Послухати «Зимову стежку»](docs/zymova-stezhka.mp3)**: оповідачка, два герої й музика Шумана. Усе зроблено в Балакуні.

## Як почати

1. Завантажте **Balakun.exe** зі [сторінки релізів](https://github.com/sliusardev/balakun/releases/latest). Встановлювати нічого не треба: ні Python, ні .NET.
2. Запустіть файл і натисніть **«Завантажити модель»** (565 МБ, один раз). Перед цим можна вибрати папку, наприклад на диску D.
3. Вставте текст і натисніть **«Озвучити»**.

> [!NOTE]
> Програма поки не має цифрового підпису, тому Windows може показати синє вікно «Windows захистила ваш ПК». Натисніть «Докладніше», а потім «Виконати в будь-якому разі». Контрольна сума файлу є в описі релізу.

## Що вміє

### Правильні наголоси

Балакун ставить наголоси за словником і змістом речення, а сумнівні слова підкреслює. Клацніть на слово, щоб вибрати інший варіант. Для слів на зразок «замок» програма підкаже, що є що.

<p align="center"><img src="docs/img/stress.png" alt="Вибір наголосу: за́мок, споруда, або замо́к, на дверях" width="820"><br><sub>За́мок чи замо́к? Вибираєте за значенням, одним клацанням.</sub></p>

Виправлене слово запам'ятовується для всіх текстів. А слова, у яких помиляються найчастіше, уже вбудовано.

<p align="center"><img src="docs/img/dictionary.png" alt="Вікно «Мої наголоси» зі словами дани́лко, чуга́йстер, яри́нка" width="460"><br><sub>Імена казкових героїв досить навчити один раз.</sub></p>

### Ролі: кожному герою свій голос

Напишіть «Сова: Бери лопату!», і репліку прочитає голос Сови, а саме ім'я вголос не прозвучить. Або виділіть слова в тексті й скажіть, хто їх говорить.

<p align="center"><img src="docs/img/roles.png" alt="Вікно ролей: Їжачок і Сова, кожен зі своїм голосом" width="640"><br><sub>Програма сама знаходить героїв і пропонує їм різні голоси.</sub></p>

### Одне речення замість усього тексту

Речення підсвічується, поки звучить. Якщо якесь вийшло не так, переозвучте лише його: жвавіше, спокійніше, повільніше, вищим голосом. Решта запису не зміниться.

<p align="center"><img src="docs/img/sentence.png" alt="Вибір, як переозвучити одне речення" width="820"><br><sub>Натискайте кілька разів, щоб підсилити. «Як спочатку» все поверне.</sub></p>

### Книжки розділами

Довгий текст ділиться на розділи сам, за заголовками. Кожен розділ стає окремим MP3, тож готове не пропаде, навіть якщо зупинитися на середині.

<p align="center"><img src="docs/img/chapters.png" alt="Книжка з чотирьох розділів, готова до озвучення" width="600"><br><sub>Позначте потрібні розділи й виберіть папку.</sub></p>

### Музика тлом

Вісім записів класики вже в програмі. Музика сама стихає під голосом і повертається в паузах. Можна додати й власний файл.

### 29 голосів і ще один, ваш

Жіночі, чоловічі та юнацькі голоси, до кожного є проба. Улюблені позначте зірочкою. А ще можна додати власний: досить 15–30 секунд запису з мікрофона або файлу.

<p align="center"><img src="docs/img/voice.png" alt="Створення власного голосу з запису" width="480"><br><sub>Програма підкаже, що прочитати, щоб голос вийшов виразним. Додавайте лише свій голос або той, на який маєте дозвіл.</sub></p>

### Збережені тексти

Усе, що ви озвучили або зберегли, лежить у списку з категоріями й пошуком. Разом із текстом зберігаються голос, ролі, стиль і музика.

<p align="center"><img src="docs/img/saved.png" alt="Список збережених текстів із категоріями Казки, Уроки, Подкаст" width="820"><br><sub>Старий текст можна переглянути, не втрачаючи того, над чим працюєте зараз.</sub></p>

### Нічого зайвого на екрані

На видноті лише те, що натискають щоразу. Решта в меню «Файл» та «Інструменти» і під правою кнопкою миші на слові.

<p align="center"><img src="docs/img/menu.png" alt="Меню «Файл»: новий текст, відкрити файл, збережені тексти, зберегти аудіо, озвучити розділами" width="820"><br><sub>Озвучити можна й з клавіатури: Ctrl+Enter.</sub></p>

## Пишете тексти з ChatGPT або Claude?

Дайте помічнику [пам'ятку з розмітки](docs/rozmitka.md), і він одразу напише текст із наголосами, паузами й ролями так, як розуміє Балакун. Вона є і в самій програмі: «Налаштування», кнопка «Скопіювати».

| Що написати | Що буде |
|---|---|
| `Чуга+йстер` | наголос на «а» |
| `Вовк: Хто там?` | рядок голосом Вовка, без імені |
| `{Вовк: Хто там?} — проревів вовк.` | репліка голосом Вовка, решта голосом оповідача |
| `# Розділ 1. Ліс` | початок нового розділу |

## Що потрібно

- Windows 10 або 11, 64-розрядна
- близько 1 ГБ вільного місця разом із моделлю
- відеокарта не потрібна, усе рахує процесор

## Чого поки немає

- Інших мов: Балакун читає лише українською.
- Справжніх емоцій: модель майже не розрізняє «?» та «!». Настрій можна трохи змінити переозвученням речення.
- Повної безпомилковості в наголосах. Якщо програма вперто помиляється в поширеному слові, [напишіть про це](https://github.com/sliusardev/balakun/issues).

<details>
<summary><b>Для розробників: як це влаштовано і як зібрати</b></summary>

<br>

Вікно написано на C# (WPF, .NET 10), рушій на Python з ONNX Runtime, без PyTorch. Рушій працює окремим процесом і спілкується з вікном рядками JSON. Усе разом пакується в один exe.

```
app/         вікно програми
app.tests/   тести збереження, словника, завантаження (xUnit)
app.uitests/ тести справжнього вікна: клацання, меню, мікрофон
engine/      рушій: наголоси, числа, синтез, ролі, музика
docs/        пам'ятка з розмітки та зображення
tools/       збірка, піктограма, музика
```

Потрібні [.NET SDK 10](https://dotnet.microsoft.com/download) та [uv](https://docs.astral.sh/uv/). У PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File tools/build.ps1 -KeepVersion
```

Готовий файл буде в `dist\Balakun.exe`. Модель для тестів завантажує `uv run tools/get_models.py .work/data/models`. Далі:

```powershell
dotnet test app.tests
dotnet test app.uitests
powershell -ExecutionPolicy Bypass -File tools/smoke.ps1
```

Тести рушія запускаються через `pytest` у папці `engine`. Остання команда вище перевіряє перший запуск готового файлу: завантаження моделі, озвучення, закриття. Усе це GitHub Actions виконує після кожної зміни, а коли з'являється мітка `v*`, викладає реліз.

</details>

## Завдяки кому це працює

Балакун стоїть на роботі людей, які відкрили свої моделі й записи для всіх. Дякую!

| Що | Хто | Ліцензія |
|---|---|---|
| Модель голосу [HolosTTS](https://huggingface.co/patriotyk/HolosTTS) | Сергій Стецкович | MIT |
| [29 голосів](https://huggingface.co/datasets/Morkon/holos-voices-uk-cc0) із записів Mozilla Common Voice | Morkon | CC0 |
| Наголоси [ukrainian-word-stress](https://github.com/lang-uk/ukrainian-word-stress) і ukrainian-accentor, [версія ONNX](https://huggingface.co/twilezha/ukrainian-stress-onnx) | lang-uk, twilezha | MIT |
| Розбір речень [Stanza](https://huggingface.co/stanfordnlp/stanza-uk) | Stanford NLP | Apache 2.0 |
| Числа й скорочення [lilnormalizer-uk](https://huggingface.co/skypro1111/lilnormalizer-uk) | Сергій Кравченко | Apache 2.0 |
| Транскрипція [ipa-uk](https://github.com/lang-uk/ipa-uk) | lang-uk | MIT |

<details>
<summary><b>Музика в програмі</b></summary>

<br>

| Назва в програмі | Композитор | Виконання | Ліцензія та джерело |
|---|---|---|---|
| Ніжна: «Мрії» | Роберт Шуман | запис Musopen | [суспільне надбання](https://commons.wikimedia.org/wiki/File:Robert_Schumann_-_scenes_from_childhood,_op._15_-_vii._dreaming.ogg) |
| На ніч: «Дитина засинає» | Роберт Шуман | запис Musopen | [суспільне надбання](https://commons.wikimedia.org/wiki/File:Robert_Schumann_-_scenes_from_childhood,_op._15_-_xii._child_falling_asleep.ogg) |
| Спокійна: «Арія» | Йоганн Себастьян Бах | запис Musopen | [CC0](https://commons.wikimedia.org/wiki/File:Bach,_Goldberg_Variations,_Aria_%28Musopen_version%29.ogg) |
| Світла: «Щастя» | Роберт Шуман | запис Musopen | [суспільне надбання](https://commons.wikimedia.org/wiki/File:Robert_Schumann_-_scenes_from_childhood,_op._15_-_v._happiness.ogg) |
| Урочиста: «Хорал» | Йоганн Себастьян Бах | оркестр Gli Armonici | [CC0](https://commons.wikimedia.org/wiki/File:Bach,_BWV_147,_10._Jesus_bleibet_meine_Freude.ogg) |
| Жвава: «Алегро» | Томазо Альбіноні | запис Musopen | [CC0](https://commons.wikimedia.org/wiki/File:Albinoni,_Concerto_for_Oboe_and_Strings_No._2_in_D_minor,_Op._9,_III._Allegro.ogg) |
| Святкова: увертюра «Кармен» | Жорж Бізе | запис Musopen | [CC0](https://commons.wikimedia.org/wiki/File:Carmen_-_Prelude_to_Act_1.ogg) |
| Пригоди: «У печері гірського короля» | Едвард Гріг | Чеський національний симфонічний оркестр | [суспільне надбання](https://commons.wikimedia.org/wiki/File:Musopen_-_In_the_Hall_Of_The_Mountain_King.ogg) |

Записи взято з Wikimedia Commons, вирівняно за гучністю й збережено в MP3.

</details>

Перелік усіх бібліотек та їхніх ліцензій: [THIRD-PARTY.md](THIRD-PARTY.md).

## Ліцензія

Код Балакуна відкрито за ліцензією [MIT](LICENSE): користуйтеся, змінюйте, поширюйте. Модель, голоси, музика й бібліотеки мають власні ліцензії, вказані вище.
