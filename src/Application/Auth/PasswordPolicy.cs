using System.Security.Cryptography;

namespace Application.Auth;

/// <summary>Regra de senha e gerador de senha provisória.</summary>
public static class PasswordPolicy
{
    /// <summary>Senha do seed (pública no repositório): nunca vale como senha definitiva.</summary>
    public const string SeedPassword = "Admin@123";

    /// <summary>
    /// Mensagem do problema, ou nulo se a senha serve. Sem regra de força (o dono escolhe a senha que quiser): só não
    /// pode ser vazia, longa demais nem a senha pública do seed.
    /// </summary>
    public static string? Problem(string? password, string username)
    {
        if (string.IsNullOrEmpty(password)) return "Digite a senha.";
        if (password.Length > 128) return "A senha pode ter no máximo 128 caracteres.";
        if (password == SeedPassword) return "Essa é a senha de exemplo do sistema. Escolha outra.";
        return null;
    }

    /// <summary>Senha provisória legível (sem 0/O, 1/l/I): 4 letras, 4 números e 2 letras.</summary>
    public static string Temporary()
    {
        const string letters = "abcdefghjkmnpqrstuvwxyz";
        const string digits = "23456789";
        Span<char> s = stackalloc char[10];
        for (var i = 0; i < s.Length; i++)
        {
            var pool = i is >= 4 and < 8 ? digits : letters;
            s[i] = pool[RandomNumberGenerator.GetInt32(pool.Length)];
        }
        return new string(s);
    }
}
