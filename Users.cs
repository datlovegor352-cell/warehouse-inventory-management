using MySqlConnector;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
public record UserInput(string Login,string Password,string FullName,string Role,bool Blocked);
public record LoginInput(string Login,string Password,int[] Pieces);
public record LoginResult(bool Success,string Message,int? UserId=null,string? Role=null);
public static class Users
{
    public const string Wrong="Вы ввели неверный логин или пароль. Пожалуйста проверьте ещё раз введенные данные";
    public const string Blocked="Вы заблокированы. Обратитесь к администратору";
    public static string Hash(string password)
    {
        byte[] salt=RandomNumberGenerator.GetBytes(16);
        byte[] hash=Rfc2898DeriveBytes.Pbkdf2(password,salt,100000,HashAlgorithmName.SHA256,32);
        return $"100000:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
    }
    public static bool Verify(string password,string value)
    {
        var v=value.Split(':');var actual=Rfc2898DeriveBytes.Pbkdf2(password,Convert.FromBase64String(v[1]),int.Parse(v[0]),HashAlgorithmName.SHA256,32);
        return CryptographicOperations.FixedTimeEquals(actual,Convert.FromBase64String(v[2]));
    }
    public static string Normalize(string login)=>login.Trim().ToLowerInvariant();
    static void Validate(UserInput u,bool passwordRequired)
    {
        if(!Regex.IsMatch(Normalize(u.Login),"^[a-z0-9_-]{4,64}$"))throw new ArgumentException("Логин: 4–64 латинских буквы, цифры, _ или -.");
        if((passwordRequired||u.Password.Length>0)&&u.Password.Length<8)throw new ArgumentException("Пароль: не менее 8 символов.");
        if(string.IsNullOrWhiteSpace(u.FullName)||u.FullName.Length>160)throw new ArgumentException("Заполнить имя (до 160 символов).");
        if(u.Role is not ("Administrator" or "User"))throw new ArgumentException("Неизвестная роль.");
    }
    public static int Add(MySqlConnection c,UserInput u)
    {
        Validate(u,true);
        using var cmd=Database.Cmd(c,"""
            INSERT INTO users(login,password_hash,full_name,role,blocked)
            VALUES(@login,@hash,@name,@role,@blocked)
            """,("@login",Normalize(u.Login)),("@hash",Hash(u.Password)),
            ("@name",u.FullName.Trim()),("@role",u.Role),("@blocked",u.Blocked));
        cmd.ExecuteNonQuery();
        return checked((int)cmd.LastInsertedId);
    }
    public static void Edit(MySqlConnection c,int id,UserInput u)
    {
        Validate(u,false);
        using var cmd=Database.Cmd(c,"""
            UPDATE users SET login=@login,full_name=@name,role=@role,
                password_hash=COALESCE(@hash,password_hash),
                failed_attempts=IF(blocked AND NOT @blocked,0,failed_attempts),
                blocked=@blocked WHERE id=@id
            """,("@login",Normalize(u.Login)),("@name",u.FullName.Trim()),("@role",u.Role),
            ("@hash",u.Password.Length==0?null:Hash(u.Password)),("@blocked",u.Blocked),("@id",id));
        if(cmd.ExecuteNonQuery()==0) throw new ArgumentException("Пользователь не найден.");
    }
    public static LoginResult Login(MySqlConnection c,LoginInput u,bool puzzleOk)
    {
        if(string.IsNullOrWhiteSpace(u.Login)||string.IsNullOrWhiteSpace(u.Password))
            return new(false,Wrong);
        using var tx=c.BeginTransaction();
        var result=Authenticate(c,u,puzzleOk);
        tx.Commit();
        return result;
    }
    internal static LoginResult Authenticate(MySqlConnection c,LoginInput u,bool puzzleOk)
    {
        if(string.IsNullOrWhiteSpace(u.Login)||string.IsNullOrWhiteSpace(u.Password))
            return new(false,Wrong);
        var user=Database.Rows(c,"SELECT * FROM users WHERE login=@login FOR UPDATE",
            ("@login",Normalize(u.Login))).SingleOrDefault();
        if(user==null)return new(false,Wrong);
        if(Convert.ToBoolean(user["blocked"]))return new(false,Blocked);
        int id=Convert.ToInt32(user["id"]);
        bool success=Verify(u.Password,(string)user["password_hash"]!) && puzzleOk;
        int errors=success?0:Math.Min(3,Convert.ToInt32(user["failed_attempts"])+1);
        Database.Exec(c,"UPDATE users SET failed_attempts=@errors,blocked=@block WHERE id=@id",
            ("@errors",errors),("@block",errors==3),("@id",id));
        return success?new(true,"Вы успешно авторизовались",id,(string)user["role"]!)
            :new(false,errors==3?Blocked:Wrong);
    }
}
