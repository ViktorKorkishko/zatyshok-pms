using Zatyshok.Domain.Modules.Identity.Events;

namespace Zatyshok.Infrastructure.Modules.Notifications;

/// <summary>
/// Texts of the account letters (FR-01, UC-01, UC-03, UC-10). The links and the temporary password are secrets:
/// the letter is the only place where they are written in clear text (12.8.5).
/// </summary>
internal static class AccountLetterText
{
    /// <summary>The end of every letter of the system.</summary>
    internal const string Footer = "Лист надіслано автоматично, відповідати на нього не потрібно.\nМережа готелів «Затишок»";

    public static Letter EmailConfirmation(GuestRegistered registered, string link) => new(
        "Підтвердьте електронну пошту – Затишок",
        $"""
        Доброго дня, {registered.FirstName}!

        Ви зареєструвалися на порталі мережі готелів «Затишок». Щоб завершити реєстрацію, підтвердьте електронну пошту за посиланням:
        {link}

        Посилання діє 24 години. Якщо ви не реєструвалися, не зважайте на цей лист: непідтверджений обліковий запис буде видалено.

        {Footer}
        """);

    public static Letter PasswordReset(PasswordResetRequested requested, string link) => new(
        "Відновлення пароля – Затишок",
        $"""
        Доброго дня!

        Ми отримали запит на відновлення пароля облікового запису {requested.Email}. Щоб задати новий пароль, перейдіть за посиланням:
        {link}

        Посилання діє 1 годину і спрацьовує один раз. Якщо ви не просили відновити пароль, не зважайте на цей лист: пароль залишиться попереднім.

        {Footer}
        """);

    public static Letter TemporaryPassword(TemporaryPasswordIssued issued, string loginPage)
    {
        var intro = issued.IsNewAccount
            ? "Адміністратор створив для вас обліковий запис у робочому місці персоналу мережі готелів «Затишок»."
            : "Адміністратор скинув пароль вашого облікового запису в робочому місці персоналу мережі готелів «Затишок». Попередні сесії завершено.";

        return new Letter(
            issued.IsNewAccount ? "Ваш обліковий запис – Затишок" : "Пароль скинуто – Затишок",
            $"""
            Доброго дня, {issued.FullName}!

            {intro}

            Логін: {issued.Email}
            Тимчасовий пароль: {issued.TemporaryPassword}

            Увійдіть за адресою {loginPage}. Під час першого входу система попросить замінити тимчасовий пароль на власний.

            Якщо ви не очікували цього листа, повідомте адміністратора мережі.

            {Footer}
            """);
    }
}
