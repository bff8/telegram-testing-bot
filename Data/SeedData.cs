using Microsoft.Data.Sqlite;

namespace TestingBot.Data;

public static class SeedData
{
    public static void EnsureSeeded(SqliteConnection connection)
    {
        using var check = connection.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM Tests";
        var count = Convert.ToInt32(check.ExecuteScalar());
        if (count > 0)
        {
            return;
        }

        using var transaction = connection.BeginTransaction();

        foreach (var test in Tests)
        {
            var testId = InsertTest(connection, transaction, test);

            for (var index = 0; index < test.Questions.Length; index++)
            {
                var question = test.Questions[index];
                var questionId = InsertQuestion(connection, transaction, testId, question, index + 1);
                InsertOptions(connection, transaction, questionId, question);
            }
        }

        transaction.Commit();
    }

    private static int InsertTest(SqliteConnection connection, SqliteTransaction transaction, TestSeed test)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "INSERT INTO Tests (Title, Description, TimeLimitMinutes) " +
            "VALUES ($title, $description, $limit); SELECT last_insert_rowid();";
        command.Parameters.AddWithValue("$title", test.Title);
        command.Parameters.AddWithValue("$description", test.Description);
        command.Parameters.AddWithValue("$limit", test.TimeLimitMinutes);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static int InsertQuestion(
        SqliteConnection connection,
        SqliteTransaction transaction,
        int testId,
        QuestionSeed question,
        int sortOrder)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "INSERT INTO Questions (TestId, Text, SortOrder) " +
            "VALUES ($testId, $text, $sortOrder); SELECT last_insert_rowid();";
        command.Parameters.AddWithValue("$testId", testId);
        command.Parameters.AddWithValue("$text", question.Text);
        command.Parameters.AddWithValue("$sortOrder", sortOrder);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static void InsertOptions(
        SqliteConnection connection,
        SqliteTransaction transaction,
        int questionId,
        QuestionSeed question)
    {
        var options = new List<string>(question.WrongOptions);
        options.Insert(question.CorrectIndex, question.CorrectOption);

        for (var index = 0; index < options.Count; index++)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                "INSERT INTO Options (QuestionId, Text, IsCorrect) " +
                "VALUES ($questionId, $text, $isCorrect)";
            command.Parameters.AddWithValue("$questionId", questionId);
            command.Parameters.AddWithValue("$text", options[index]);
            command.Parameters.AddWithValue("$isCorrect", index == question.CorrectIndex ? 1 : 0);
            command.ExecuteNonQuery();
        }
    }

    private sealed record TestSeed(string Title, string Description, int TimeLimitMinutes, QuestionSeed[] Questions);

    private sealed record QuestionSeed(string Text, string CorrectOption, string[] WrongOptions, int CorrectIndex);

    private static readonly TestSeed[] Tests =
    {
        new(
            "Основы C#",
            "Базовые понятия языка C# и платформы .NET",
            15,
            new QuestionSeed[]
            {
                new("Какой тип данных используется для хранения целого числа?", "int", new[] { "string", "bool", "double" }, 2),
                new("Какое ключевое слово объявляет константу?", "const", new[] { "static", "readonly", "var" }, 0),
                new("Что означает void в сигнатуре метода?", "Метод не возвращает значение", new[] { "Метод возвращает null", "Метод возвращает 0", "Метод асинхронный" }, 3),
                new("Какой оператор проверяет равенство значений?", "==", new[] { "=", "!=", "=>" }, 1),
                new("Какой цикл гарантированно выполнится хотя бы один раз?", "do-while", new[] { "while", "for", "foreach" }, 2),
                new("Какой модификатор доступа делает член класса доступным только внутри класса?", "private", new[] { "public", "protected", "internal" }, 3),
                new("Что делает оператор break внутри цикла?", "Прерывает цикл", new[] { "Пропускает текущую итерацию", "Завершает программу", "Возвращает значение" }, 0),
                new("Какой тип используется для хранения текста?", "string", new[] { "char", "text", "varchar" }, 1),
                new("Что такое массив?", "Набор элементов одного типа", new[] { "Список разных типов", "Коллекция ключ-значение", "Строка символов" }, 3),
                new("Как называется среда выполнения .NET?", "CLR", new[] { "JVM", "V8", "ART" }, 0)
            }),
        new(
            "HTML, CSS и JavaScript",
            "Основы вёрстки и поведения страницы в браузере",
            15,
            new QuestionSeed[]
            {
                new("Какой тег задаёт заголовок первого уровня?", "<h1>", new[] { "<head>", "<title>", "<header>" }, 1),
                new("Какой атрибут задаёт адрес ссылки?", "href", new[] { "src", "link", "url" }, 3),
                new("Какое CSS-свойство задаёт цвет текста?", "color", new[] { "background", "font", "text-color" }, 0),
                new("Каким тегом подключают JavaScript?", "<script>", new[] { "<js>", "<style>", "<link>" }, 2),
                new("Что возвращает функция fetch?", "Promise", new[] { "Строку", "Массив", "Объект XMLHttpRequest" }, 0),
                new("Какой метод находит элемент по id?", "getElementById", new[] { "querySelectorAll", "getElementsByClassName", "createElement" }, 1),
                new("Какой тег создаёт маркированный список?", "<ul>", new[] { "<ol>", "<li>", "<list>" }, 3),
                new("Какое свойство задаёт внутренний отступ элемента?", "padding", new[] { "margin", "border", "gap" }, 2),
                new("Какой оператор сравнивает значения строго, без приведения типов?", "===", new[] { "==", "=", "!=" }, 0),
                new("Что такое DOM?", "Объектная модель документа", new[] { "Язык разметки", "База данных браузера", "Сетевой протокол" }, 2)
            }),
        new(
            "Базы данных и SQL",
            "Реляционная модель и основные команды SQL",
            15,
            new QuestionSeed[]
            {
                new("Какая команда SQL выбирает данные?", "SELECT", new[] { "INSERT", "UPDATE", "DELETE" }, 3),
                new("Что делает первичный ключ?", "Однозначно идентифицирует строку", new[] { "Хранит текст", "Ускоряет сортировку", "Создаёт индекс" }, 1),
                new("Какая команда добавляет строку в таблицу?", "INSERT", new[] { "SELECT", "ALTER", "CREATE" }, 0),
                new("Какое ключевое слово фильтрует строки?", "WHERE", new[] { "HAVING", "ORDER BY", "GROUP BY" }, 2),
                new("Что делает JOIN?", "Соединяет строки таблиц по условию", new[] { "Удаляет дубликаты", "Сортирует строки", "Создаёт таблицу" }, 1),
                new("Какая команда изменяет данные?", "UPDATE", new[] { "SELECT", "INSERT", "DROP" }, 0),
                new("Что делает DISTINCT?", "Убирает дубликаты", new[] { "Сортирует", "Группирует", "Ограничивает" }, 3),
                new("Что такое внешний ключ?", "Ссылка на первичный ключ другой таблицы", new[] { "Уникальный индекс", "Первичный ключ", "Триггер" }, 2),
                new("Какое предложение задаёт сортировку?", "ORDER BY", new[] { "GROUP BY", "WHERE", "LIMIT" }, 0),
                new("Что возвращает COUNT(*)?", "Количество строк", new[] { "Сумму значений", "Среднее значение", "Максимум" }, 1)
            })
    };
}
