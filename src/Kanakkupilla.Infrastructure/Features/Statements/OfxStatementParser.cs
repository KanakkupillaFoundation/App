using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Infrastructure.Services;

internal static class OfxStatementParser
{
    public const string SgmlSchemaVersion = "ofx-sgml-v1";
    public const string XmlSchemaVersion = "ofx-xml-v2";

    private const int MaximumElements = 100_000;
    private const int MaximumDepth = 64;
    private const int MaximumRows = 10_000;
    private const int MaximumReferenceLength = 120;
    private const int MaximumAccountIdentifierLength = 120;
    private const int MaximumNoteLength = 500;
    private const decimal MaximumMoney = 999_999_999_999_999.99m;

    public static ParsedOfxStatement Parse(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0)
            throw new InvalidDataException("The OFX file is empty.");

        var header = ReadTextPrefix(bytes);
        var isXml = IsXmlOfx(header);
        var root = isXml ? ParseXml(bytes) : ParseSgml(bytes, header);
        ValidateDocumentShape(root);
        return ParseStatement(root, isXml);
    }

    private static ParsedOfxStatement ParseStatement(XElement root, bool isXml)
    {
        if (!NameIs(root, "OFX"))
            throw new InvalidDataException("The file does not contain an OFX document root.");

        var statements = root.Descendants()
            .Where(element => NameIs(element, "STMTRS") || NameIs(element, "CCSTMTRS"))
            .ToList();
        if (statements.Count != 1)
        {
            throw new InvalidDataException(
                "An OFX import must contain exactly one bank or credit-card statement account.");
        }

        var statement = statements[0];
        ValidateResponseStatus(statement);
        var isCreditCard = NameIs(statement, "CCSTMTRS");
        var accountContainer = RequiredChild(statement, isCreditCard ? "CCACCTFROM" : "BANKACCTFROM");
        var accountIdentifier = RequiredValue(accountContainer, "ACCTID", MaximumAccountIdentifierLength);
        var accountDisplay = $"{(isCreditCard ? "Credit card" : "Bank account")} ending {LastCharacters(accountIdentifier, 4)}";
        var currency = ParseCurrency(RequiredValue(statement, "CURDEF", 10));
        var transactionList = RequiredChild(statement, "BANKTRANLIST");
        var periodStart = ParseDate(RequiredValue(transactionList, "DTSTART", 64), "DTSTART");
        var periodEnd = ParseDate(RequiredValue(transactionList, "DTEND", 64), "DTEND");
        if (periodStart > periodEnd)
            throw new InvalidDataException("The OFX statement start date cannot be after its end date.");

        var transactionElements = transactionList.Elements()
            .Where(element => NameIs(element, "STMTTRN"))
            .ToList();
        if (transactionElements.Count == 0)
            throw new InvalidDataException("The OFX statement must contain at least one posted transaction.");
        if (transactionElements.Count > MaximumRows)
            throw new InvalidDataException($"An OFX statement cannot exceed {MaximumRows} posted transactions.");

        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var transactions = new List<ParsedOfxTransaction>(transactionElements.Count);
        for (var index = 0; index < transactionElements.Count; index++)
        {
            var element = transactionElements[index];
            var sourceIndex = index + 1;
            var reference = RequiredValue(element, "FITID", MaximumReferenceLength);
            if (!references.Add(reference))
                throw new InvalidDataException($"OFX FITID '{reference}' appears more than once in the file.");

            var date = ParseDate(RequiredValue(element, "DTPOSTED", 64), $"transaction {sourceIndex} DTPOSTED");
            if (date < periodStart || date > periodEnd)
                throw new InvalidDataException($"OFX transaction {sourceIndex} is outside the declared statement period.");

            var ofxType = OptionalValue(element, "TRNTYPE", 40);
            if (string.Equals(ofxType, "XFER", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"OFX transaction {sourceIndex} is a transfer. Record both transfer sides explicitly instead.");
            }

            var signedAmount = ParseMoney(
                RequiredValue(element, "TRNAMT", 64),
                $"transaction {sourceIndex} TRNAMT",
                allowZero: false);
            var type = signedAmount > 0m ? TransactionType.Income : TransactionType.Expense;
            var category = type == TransactionType.Income ? "other_income" : "other";
            var note = CombineNote(
                OptionalValue(element, "NAME", 255),
                OptionalValue(element, "MEMO", MaximumNoteLength));

            transactions.Add(new ParsedOfxTransaction(
                sourceIndex,
                reference,
                date,
                type,
                decimal.Abs(signedAmount),
                currency,
                category,
                note));
        }

        var ledgerBalance = RequiredChild(statement, "LEDGERBAL");
        var closingBalance = ParseMoney(
            RequiredValue(ledgerBalance, "BALAMT", 64),
            "LEDGERBAL BALAMT",
            allowZero: true);
        var movement = transactions.Sum(transaction =>
            transaction.TransactionType == TransactionType.Income
                ? transaction.Amount
                : -transaction.Amount);
        var openingBalance = closingBalance - movement;
        ValidateDerivedMoney(openingBalance, "derived opening balance");

        return new ParsedOfxStatement(
            isXml ? XmlSchemaVersion : SgmlSchemaVersion,
            isXml ? StatementImportSourceFormat.OfxXml : StatementImportSourceFormat.OfxSgml,
            accountDisplay,
            currency,
            periodStart,
            periodEnd,
            openingBalance,
            closingBalance,
            transactions);
    }

    private static void ValidateResponseStatus(XElement statement)
    {
        var response = statement.Parent;
        if (response is null)
            return;
        var status = response.Elements().FirstOrDefault(element => NameIs(element, "STATUS"));
        var code = status?.Elements().FirstOrDefault(element => NameIs(element, "CODE"))?.Value.Trim();
        if (code is not null && code != "0")
            throw new InvalidDataException($"The OFX statement response reports failure status {code}.");
    }

    private static XElement ParseXml(byte[] bytes)
    {
        var start = FindXmlStart(bytes);
        using var stream = new MemoryStream(bytes, start, bytes.Length - start, writable: false);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            MaxCharactersFromEntities = 0,
            MaxCharactersInDocument = bytes.Length,
        };

        try
        {
            using var reader = XmlReader.Create(stream, settings);
            return XDocument.Load(reader, LoadOptions.None).Root
                ?? throw new InvalidDataException("The OFX XML document has no root element.");
        }
        catch (XmlException exception)
        {
            throw new InvalidDataException("The OFX XML document is malformed or uses a prohibited declaration.", exception);
        }
    }

    private static XElement ParseSgml(byte[] bytes, string header)
    {
        var encoding = ResolveSgmlEncoding(header);
        string text;
        try
        {
            text = encoding.GetString(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("The OFX SGML document uses invalid text encoding.", exception);
        }

        var documentStart = text.IndexOf("<OFX", StringComparison.OrdinalIgnoreCase);
        if (documentStart < 0)
            throw new InvalidDataException("The file does not contain an OFX document root.");

        return ParseSgmlElements(text.AsSpan(documentStart));
    }

    private static XElement ParseSgmlElements(ReadOnlySpan<char> source)
    {
        var stack = new Stack<XElement>();
        XElement? root = null;
        var elementCount = 0;
        var index = 0;
        var closedRoot = false;

        while (index < source.Length)
        {
            var tagStartOffset = source[index..].IndexOf('<');
            if (tagStartOffset < 0)
            {
                AppendText(stack, source[index..]);
                break;
            }

            var tagStart = index + tagStartOffset;
            AppendText(stack, source[index..tagStart]);
            if (source[tagStart..].StartsWith("<!--", StringComparison.Ordinal))
            {
                var commentEnd = source[(tagStart + 4)..].IndexOf("-->", StringComparison.Ordinal);
                if (commentEnd < 0)
                    throw new InvalidDataException("The OFX SGML document contains an unterminated comment.");
                index = tagStart + 4 + commentEnd + 3;
                continue;
            }

            var tagEndOffset = source[tagStart..].IndexOf('>');
            if (tagEndOffset < 0)
                throw new InvalidDataException("The OFX SGML document contains an unterminated tag.");
            var tagEnd = tagStart + tagEndOffset;
            var token = source[(tagStart + 1)..tagEnd].Trim();
            index = tagEnd + 1;
            if (token.Length == 0)
                throw new InvalidDataException("The OFX SGML document contains an empty tag.");
            if (token[0] is '!' or '?')
                continue;

            var isClosing = token[0] == '/';
            var isSelfClosing = !isClosing && token[^1] == '/';
            if (isClosing)
                token = token[1..].Trim();
            if (isSelfClosing)
                token = token[..^1].Trim();
            var tagName = ParseTagName(token);

            if (isClosing)
            {
                CloseTo(stack, tagName);
                if (stack.Count == 0 && root is not null && NameIs(root, tagName))
                    closedRoot = true;
                continue;
            }

            ClosePendingLeaf(stack);
            if (++elementCount > MaximumElements)
                throw new InvalidDataException($"An OFX document cannot exceed {MaximumElements} elements.");
            if (stack.Count >= MaximumDepth)
                throw new InvalidDataException($"An OFX document cannot exceed {MaximumDepth} nested elements.");

            var element = new XElement(tagName);
            if (stack.TryPeek(out var parent))
                parent.Add(element);
            else if (root is null)
                root = element;
            else
                throw new InvalidDataException("The OFX SGML document contains more than one root element.");

            if (!isSelfClosing)
                stack.Push(element);
        }

        ClosePendingLeaf(stack);
        if (root is null || !closedRoot || stack.Count != 0)
            throw new InvalidDataException("The OFX SGML document has unclosed container elements.");
        return root;
    }

    private static void AppendText(Stack<XElement> stack, ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || !stack.TryPeek(out var element))
            return;
        var decoded = DecodeSgmlEntities(text);
        if (decoded.Length > 0)
            element.Add(new XText(decoded));
    }

    private static string DecodeSgmlEntities(ReadOnlySpan<char> value)
    {
        var decoded = new StringBuilder(value.Length);
        var index = 0;
        while (index < value.Length)
        {
            if (value[index] != '&')
            {
                decoded.Append(value[index++]);
                continue;
            }

            var searchLength = Math.Min(16, value.Length - index - 1);
            var terminatorOffset = value.Slice(index + 1, searchLength).IndexOf(';');
            if (terminatorOffset < 0)
            {
                decoded.Append(value[index++]);
                continue;
            }

            var entity = value.Slice(index + 1, terminatorOffset);
            var replacement = entity switch
            {
                "amp" => "&",
                "lt" => "<",
                "gt" => ">",
                "quot" => "\"",
                "apos" => "'",
                "nbsp" => "\u00a0",
                _ => TryDecodeNumericEntity(entity),
            };
            if (replacement is null)
            {
                decoded.Append(value[index++]);
                continue;
            }

            decoded.Append(replacement);
            index += terminatorOffset + 2;
        }
        return decoded.ToString();
    }

    private static string? TryDecodeNumericEntity(ReadOnlySpan<char> entity)
    {
        if (entity.Length < 2 || entity[0] != '#')
            return null;
        var hexadecimal = entity.Length > 2 && entity[1] is 'x' or 'X';
        var digits = entity[(hexadecimal ? 2 : 1)..];
        if (!int.TryParse(
                digits,
                hexadecimal ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var codePoint) ||
            !Rune.IsValid(codePoint))
        {
            return null;
        }
        return char.ConvertFromUtf32(codePoint);
    }

    private static void ClosePendingLeaf(Stack<XElement> stack)
    {
        if (stack.TryPeek(out var element) &&
            !element.Elements().Any() &&
            !string.IsNullOrWhiteSpace(element.Value))
        {
            stack.Pop();
        }
    }

    private static void CloseTo(Stack<XElement> stack, string tagName)
    {
        while (stack.TryPeek(out var element) && !NameIs(element, tagName))
        {
            if (element.Elements().Any() || string.IsNullOrWhiteSpace(element.Value))
                throw new InvalidDataException($"The OFX SGML closing tag {tagName} is mismatched.");
            stack.Pop();
        }
        if (!stack.TryPeek(out var matching) || !NameIs(matching, tagName))
            throw new InvalidDataException($"The OFX SGML closing tag {tagName} has no matching start tag.");
        stack.Pop();
    }

    private static string ParseTagName(ReadOnlySpan<char> token)
    {
        if (token.IsEmpty)
            throw new InvalidDataException("The OFX SGML document contains an unsupported tag.");
        foreach (var character in token)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '_')
                throw new InvalidDataException("The OFX SGML document contains an unsupported tag.");
        }
        return token.ToString().ToUpperInvariant();
    }

    private static void ValidateDocumentShape(XElement root)
    {
        var elements = root.DescendantsAndSelf().Take(MaximumElements + 1).ToList();
        if (elements.Count > MaximumElements)
            throw new InvalidDataException($"An OFX document cannot exceed {MaximumElements} elements.");
        if (elements.Any(element => element.Ancestors().Take(MaximumDepth + 1).Count() > MaximumDepth))
            throw new InvalidDataException($"An OFX document cannot exceed {MaximumDepth} nested elements.");
    }

    private static Encoding ResolveSgmlEncoding(string header)
    {
        if (header.StartsWith('\uFEFF'))
            return new UTF8Encoding(false, true);

        var values = ParseHeaderValues(header);
        var encodingName = values.GetValueOrDefault("ENCODING")?.ToUpperInvariant();
        var charset = values.GetValueOrDefault("CHARSET")?.ToUpperInvariant();
        if (encodingName is "UTF-8" or "UTF8" || charset is "65001" or "UTF-8" or "UTF8")
            return new UTF8Encoding(false, true);
        if (encodingName == "UNICODE")
            throw new InvalidDataException("A Unicode OFX SGML file must use a supported UTF-8 encoding.");

        if (encodingName is null or "USASCII" or "ASCII")
        {
            if (charset is null or "1252" or "USASCII" or "ASCII")
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                return Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            }
            if (charset is "8859-1" or "ISO-8859-1")
                return Encoding.Latin1;
        }

        throw new InvalidDataException("The OFX SGML text encoding is not supported.");
    }

    private static Dictionary<string, string> ParseHeaderValues(string header)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in header.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith('<'))
                break;
            var separator = line.IndexOf(':');
            if (separator <= 0)
                continue;
            values[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }
        return values;
    }

    private static string ReadTextPrefix(byte[] bytes)
    {
        var length = Math.Min(bytes.Length, 4096);
        if (bytes.Length >= 2 && bytes[0] == 0xff && bytes[1] == 0xfe)
            return Encoding.Unicode.GetString(bytes, 0, length - length % 2);
        if (bytes.Length >= 2 && bytes[0] == 0xfe && bytes[1] == 0xff)
            return Encoding.BigEndianUnicode.GetString(bytes, 0, length - length % 2);
        return Encoding.ASCII.GetString(bytes, 0, length);
    }

    private static bool IsXmlOfx(string header)
    {
        var values = ParseHeaderValues(header);
        if (values.TryGetValue("OFXHEADER", out var ofxHeader))
            return ofxHeader.StartsWith('2');
        return header.Contains("<?xml", StringComparison.OrdinalIgnoreCase) ||
               header.Contains("OFXHEADER=\"2", StringComparison.OrdinalIgnoreCase) ||
               header.Contains("OFXHEADER='2", StringComparison.OrdinalIgnoreCase);
    }

    private static int FindXmlStart(byte[] bytes)
    {
        if (bytes.Length >= 2 &&
            (bytes[0] == 0xff && bytes[1] == 0xfe || bytes[0] == 0xfe && bytes[1] == 0xff) ||
            bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf)
        {
            return 0;
        }

        var prefix = ReadTextPrefix(bytes);
        var xmlDeclaration = prefix.IndexOf("<?xml", StringComparison.OrdinalIgnoreCase);
        if (xmlDeclaration >= 0)
            return xmlDeclaration;
        var ofxRoot = prefix.IndexOf("<OFX", StringComparison.OrdinalIgnoreCase);
        if (ofxRoot >= 0)
            return ofxRoot;
        throw new InvalidDataException("The file does not contain an OFX XML document root.");
    }

    private static XElement RequiredChild(XElement parent, string name)
        => parent.Elements().SingleOrDefault(element => NameIs(element, name))
            ?? throw new InvalidDataException($"The OFX statement is missing {name}.");

    private static string RequiredValue(XElement parent, string name, int maximumLength)
        => NormalizeValue(
            RequiredChild(parent, name).Value,
            name,
            maximumLength,
            required: true)!;

    private static string? OptionalValue(XElement parent, string name, int maximumLength)
    {
        var element = parent.Elements().SingleOrDefault(candidate => NameIs(candidate, name));
        return element is null ? null : NormalizeValue(element.Value, name, maximumLength, required: false);
    }

    private static string? NormalizeValue(string value, string fieldName, int maximumLength, bool required)
    {
        var normalized = value.Trim();
        if (normalized.Length == 0)
        {
            if (required)
                throw new InvalidDataException($"The OFX {fieldName} value is required.");
            return null;
        }
        if (normalized.Length > maximumLength || normalized.Any(character =>
                char.IsControl(character) && character is not '\t' and not '\r' and not '\n'))
        {
            throw new InvalidDataException($"The OFX {fieldName} value is invalid.");
        }
        return normalized;
    }

    private static Currency ParseCurrency(string value)
    {
        if (!Enum.TryParse<Currency>(value, ignoreCase: true, out var currency) || !Enum.IsDefined(currency))
            throw new InvalidDataException($"OFX currency '{value}' is not supported by this local ledger.");
        return currency;
    }

    private static DateOnly ParseDate(string value, string fieldName)
    {
        if (value.Length < 8 || !DateOnly.TryParseExact(
                value[..8],
                "yyyyMMdd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
        {
            throw new InvalidDataException($"The OFX {fieldName} date is invalid.");
        }
        return date;
    }

    private static decimal ParseMoney(string value, string fieldName, bool allowZero)
    {
        if (!decimal.TryParse(
                value,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var amount) ||
            decimal.Round(amount, 2) != amount ||
            amount is > MaximumMoney or < -MaximumMoney ||
            !allowZero && amount == 0m)
        {
            throw new InvalidDataException($"The OFX {fieldName} amount is invalid.");
        }
        return amount;
    }

    private static void ValidateDerivedMoney(decimal amount, string fieldName)
    {
        if (decimal.Round(amount, 2) != amount || amount is > MaximumMoney or < -MaximumMoney)
            throw new InvalidDataException($"The OFX {fieldName} is outside the supported ledger range.");
    }

    private static string? CombineNote(string? name, string? memo)
    {
        var values = new[] { name, memo }
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (values.Count == 0)
            return null;
        var note = string.Join(" - ", values);
        if (note.Length > MaximumNoteLength)
            throw new InvalidDataException($"The combined OFX NAME and MEMO cannot exceed {MaximumNoteLength} characters.");
        return note;
    }

    private static string LastCharacters(string value, int count)
        => value.Length <= count ? value : value[^count..];

    private static bool NameIs(XElement element, string name)
        => element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase);
}

internal sealed record ParsedOfxStatement(
    string SchemaVersion,
    StatementImportSourceFormat SourceFormat,
    string SourceAccountDisplay,
    Currency Currency,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    decimal OpeningBalance,
    decimal ClosingBalance,
    IReadOnlyList<ParsedOfxTransaction> Transactions);

internal sealed record ParsedOfxTransaction(
    int SourceIndex,
    string SourceReference,
    DateOnly TransactionDate,
    TransactionType TransactionType,
    decimal Amount,
    Currency Currency,
    string Category,
    string? Note);
