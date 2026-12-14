using System.Globalization;

namespace PrenotaConMe.Modules.Notifications.WhatsApp;

/// <summary>
/// Replies on WhatsApp, in the business's default language. {0} = business name. A link goes on its own line after
/// the text. <see cref="LinkRequest"/> is the message pre-filled by the wa.me link ({0} = business, {1} = code).
/// </summary>
internal sealed record WhatsAppTexts(
    string LinkRequest, string Linked, string InvalidCode, string Unlinked, string NotYet, string LinkFirst,
    string VoiceTooLong, string Unsupported)
{
    /// <summary>Words that unlink the number (any language, case-insensitive, whole message).</summary>
    public static readonly string[] StopWords = ["stop", "/stop", "basta", "scollega", "desvincular"];

    private static readonly Dictionary<string, WhatsAppTexts> ByLanguage = new(StringComparer.OrdinalIgnoreCase)
    {
        ["it"] = new(
            "Collega il mio account di {0}: {1}",
            "✅ Fatto! Riceverai qui conferme, modifiche e promemoria delle tue prenotazioni presso {0}, e puoi prenotare scrivendomi. Scrivi STOP per scollegarti.",
            "Questo codice non è più valido. Generane uno nuovo dalla pagina \"Le mie prenotazioni\" sul sito.",
            "Numero scollegato: non riceverai più messaggi di {0} qui.",
            "Per ora non posso prendere prenotazioni in chat: qui ricevi le notifiche di {0}. Per prenotare usa il sito.",
            "Ciao! Sono l'assistente di {0}. Per prenotare qui in chat collega prima il tuo account: apri il link qui sotto, entra in \"Le mie prenotazioni\" e tocca \"Collega\" nella sezione WhatsApp.",
            "Il messaggio vocale è troppo lungo: mandane uno più breve (massimo 1 minuto) o scrivimi.",
            "Posso leggere solo messaggi di testo e vocali."),
        ["es"] = new(
            "Vincular mi cuenta de {0}: {1}",
            "✅ ¡Listo! Recibirás aquí confirmaciones, cambios y recordatorios de tus citas en {0}, y puedes reservar escribiéndome. Escribe STOP para desvincularte.",
            "Este código ya no es válido. Genera uno nuevo desde la página \"Mis citas\" del sitio.",
            "Número desvinculado: ya no recibirás mensajes de {0} aquí.",
            "Por ahora no puedo tomar reservas por chat: aquí recibes los avisos de {0}. Para reservar usa el sitio.",
            "¡Hola! Soy el asistente de {0}. Para reservar aquí por chat vincula primero tu cuenta: abre el enlace de abajo, entra en \"Mis citas\" y toca \"Vincular\" en la sección WhatsApp.",
            "El audio es demasiado largo: envía uno más corto (máximo 1 minuto) o escríbeme.",
            "Solo puedo leer mensajes de texto y de voz."),
        ["en"] = new(
            "Link my {0} account: {1}",
            "✅ Done! You will get confirmations, changes and reminders of your bookings with {0} here, and you can book by writing to me. Send STOP to unlink.",
            "This code is no longer valid. Create a new one from the \"My bookings\" page on the website.",
            "Number unlinked: you will no longer get messages from {0} here.",
            "I cannot take bookings in chat yet: here you get the notifications of {0}. To book, use the website.",
            "Hi! I am the assistant of {0}. To book here in the chat, link your account first: open the link below, go to \"My bookings\" and tap \"Link\" in the WhatsApp section.",
            "That voice message is too long: send a shorter one (1 minute at most) or write to me.",
            "I can only read text and voice messages."),
    };

    public static WhatsAppTexts For(string language) => ByLanguage.GetValueOrDefault(language) ?? ByLanguage["it"];

    public static string Format(string text, string businessName, string? link)
    {
        var message = string.Format(CultureInfo.InvariantCulture, text, businessName);
        return string.IsNullOrWhiteSpace(link) ? message : message + "\n" + link;
    }
}
