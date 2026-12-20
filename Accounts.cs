using MySqlConnector;
using Row=System.Collections.Generic.Dictionary<string,object?>;

// Credentials, counters and blocks belong to users. The warehouse profile
// supplies the local role, site and session revision. The two IDs may differ.
public static class Accounts
{
    const string Joint = "SELECT u.id,u.blocked,u.role api_role,w.id wid,w.role,w.revision,w.warehouse_id FROM users u JOIN warehouse_users w ON w.login=u.login ";
    public static LoginResult SignIn(HttpContext h, LoginInput input, bool puzzleOk)
    {
        h.Session.Clear();
        if(string.IsNullOrWhiteSpace(input.Login)||string.IsNullOrWhiteSpace(input.Password))
            return new(false,Users.Wrong);
        using var c=Database.Open();
        using var tx=c.BeginTransaction();
        var profile=Database.Rows(c,Joint+"WHERE u.login=@l FOR UPDATE",("@l",Users.Normalize(input.Login))).SingleOrDefault();
        if(profile==null)return new(false,Users.Wrong);
        if(Convert.ToBoolean(profile["blocked"]))return new(false,Users.Blocked);
        var r=Users.Authenticate(c,input,puzzleOk);
        int wid=(int)profile["wid"]!;
        Record(c,wid,r.Success?"ok":"fail");
        if(!r.Success && r.Message==Users.Blocked){
            Record(c,wid,"block");
            Database.Exec(c,"UPDATE warehouse_users SET revision=revision+1 WHERE id=@w",("@w",wid));
        }
        tx.Commit();
        if(r.Success){
            h.Session.SetInt32("user",r.UserId!.Value);
            h.Session.SetInt32("warehouse-user",wid);
            h.Session.SetInt32("rev",(int)profile["revision"]!);
        }
        return r;
    }

    static void Record(MySqlConnection c,int wid,string outcome) =>
        Database.Exec(c,"INSERT INTO login_attempts(user_id,outcome) VALUES(@w,@o)",("@w",wid),("@o",outcome));

    static Row Find(MySqlConnection c,int id,bool warehouse=false) =>
        Database.Rows(c,Joint+(warehouse?"WHERE w.id=@id FOR UPDATE":"WHERE u.id=@id FOR UPDATE"),("@id",id))
            .SingleOrDefault()??throw new ArgumentException("Пользователь не найден.");

    public static IResult SaveWarehouse(HttpContext h,int target,string login,string password,string name,string role,int wh,bool unlock)
    {
        using var c=Database.Open();
        using var tx=c.BeginTransaction();
        int? actor=h.Session.GetInt32("user");
        if(actor==null)return Results.Unauthorized();
        var admin=Find(c,actor.Value);
        if(Convert.ToBoolean(admin["blocked"])||(int)admin["revision"]! != h.Session.GetInt32("rev")||
           (string)admin["role"]! !="admin")return Results.StatusCode(403);
        if(target==(int)admin["wid"]!)throw new ArgumentException("Используйте другую учётную запись администратора");
        if(wh<=0 || role is not ("operator" or "admin" or "keeper" or "manager"))
            throw new ArgumentException("Проверьте роль и склад");
        var old=target==0?null:Find(c,target,true);
        var blocked=old!=null && Convert.ToBoolean(old["blocked"]) && !unlock;
        var input=new UserInput(login,password,name,role=="admin"?"Administrator":"User",blocked);
        Write(c,old,input,role,wh);
        tx.Commit();
        return Results.Ok(new {ok=true});
    }

    public static int Save(int id,UserInput input)
    {
        using var c=Database.Open();
        using var tx=c.BeginTransaction();
        var old=id==0?null:Find(c,id);
        string role=input.Role=="Administrator"?"admin":old==null||old["role"] as string=="admin"?"operator":(string)old["role"]!;
        int saved=Write(c,old,input,role,old==null?1:(int)old["warehouse_id"]!);
        tx.Commit();
        return saved;
    }

    static int Write(MySqlConnection c,Row? old,UserInput input,string role,int wh)
    {
        if(old==null){
            int created=Users.Add(c,input);
            Database.Exec(c,"INSERT INTO warehouse_users(login,full_name,role,warehouse_id) VALUES(@l,@n,@r,@w)",
                ("@l",Users.Normalize(input.Login)),("@n",input.FullName.Trim()),("@r",role),("@w",wh));
            return created;
        }
        int id=(int)old["id"]!,wid=(int)old["wid"]!;
        Users.Edit(c,id,input);
        Database.Exec(c,"UPDATE warehouse_users SET login=@l,full_name=@n,role=@r,warehouse_id=@w,revision=revision+1 WHERE id=@wid",
            ("@l",Users.Normalize(input.Login)),("@n",input.FullName.Trim()),("@r",role),("@w",wh),("@wid",wid));
        if(Convert.ToBoolean(old["blocked"])&&!input.Blocked)Unblock(c,id,wid);
        return id;
    }

    static void Unblock(MySqlConnection c,int id,int wid){
        Database.Exec(c,"CALL sp_unblock(@id)",("@id",id));
        Record(c,wid,"unlock");
    }
    public static void Unlock(int id){
        using var c=Database.Open();
        using var tx=c.BeginTransaction();
        var old=Find(c,id);
        Unblock(c,id,(int)old["wid"]!);
        tx.Commit();
    }

    public static void Upgrade(MySqlConnection c)
    {
        using var tx=c.BeginTransaction();
        foreach(var w in Database.Rows(c,"SELECT * FROM warehouse_users WHERE password_hash IS NOT NULL FOR UPDATE")){
            var user=Database.Rows(c,"SELECT * FROM users WHERE login=@l FOR UPDATE",("@l",w["login"])).SingleOrDefault();
            var history=Database.Rows(c,"SELECT outcome FROM login_attempts WHERE user_id=@id ORDER BY id DESC LIMIT 3",("@id",w["id"]));
            bool blocked=history.FirstOrDefault()?["outcome"] as string=="block";
            int errors=blocked?3:history.TakeWhile(a=>a["outcome"] as string=="fail").Count();
            string role=w["role"] as string=="admin"?"Administrator":"User";
            if(user==null)
                Database.Exec(c,"INSERT INTO users(login,password_hash,full_name,role,failed_attempts,blocked) VALUES(@l,@p,@n,@r,@e,@b)",
                    ("@l",w["login"]),("@p",w["password_hash"]),("@n",w["full_name"]),("@r",role),("@e",errors),("@b",blocked));
            else{
                if(w["login"] as string!="admin"||role!="Administrator"||user["role"] as string!=role)
                    throw new InvalidOperationException("Конфликт учётных записей. Сначала переименуйте один из логинов: "+w["login"]);
                Database.Exec(c,"UPDATE users SET failed_attempts=GREATEST(failed_attempts,@e),blocked=blocked OR @b WHERE id=@id",
                    ("@e",errors),("@b",blocked),("@id",user["id"]));
            }
            Database.Exec(c,"UPDATE warehouse_users SET password_hash=NULL,revision=revision+1 WHERE id=@id",("@id",w["id"]));
        }
        Database.Exec(c,"INSERT INTO warehouse_users(login,full_name,role,warehouse_id) SELECT u.login,u.full_name,IF(u.role='Administrator','admin','operator'),1 FROM users u LEFT JOIN warehouse_users w ON w.login=u.login WHERE w.id IS NULL");
        tx.Commit();
    }
}
