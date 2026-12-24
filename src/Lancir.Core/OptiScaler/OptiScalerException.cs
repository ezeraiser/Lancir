using Lancir.Core.Services;

namespace Lancir.Core.OptiScaler;

/// <summary>Kullanıcıya olduğu gibi gösterilebilen hata (metin uygulamanın dilindedir).</summary>
public sealed class OptiScalerException(string message) : Exception(message)
{
    /// <summary>Uygulamanın diline göre iki metinden biri (Yönetici sayfası da aynı dilde açılır).</summary>
    internal static string L(string turkish, string english) => AppLanguage.IsTurkish ? turkish : english;
}
