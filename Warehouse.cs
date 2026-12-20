using System.Text.Json;
using System.Text.RegularExpressions;
using MySqlConnector;

public static class Warehouse
{
    public static IResult Handle(string action,HttpContext context,JsonElement data)
{
    var session=context.Session;
    string Field(string name)=>data.TryGetProperty(name,out var val)?val.ToString().Trim():"";
    string Required(string name)=>Field(name).Length>0?Field(name):throw new ArgumentException("Заполните обязательные поля");
    int Number(string name)=>int.TryParse(Field(name),out int n)?n:0;
    IResult Error(string message)=>Results.BadRequest(new {error=message});
    try{
        if(context.Request.Headers["X-Warehouse"]!="1" || context.Request.Host.Host is not ("127.0.0.1" or "localhost"))return Results.StatusCode(403);
        if(action=="logout"){session.Clear();return Results.Ok();}
        bool login=action=="login";
        bool solved=login && LoginPuzzle.Consume(context,LoginPuzzle.Read(data));
        using var db=new WarehouseDb();
        var id=session.GetInt32("warehouse-user")??0;
        var user=db.Query("SELECT * FROM warehouse_users WHERE "+(login?"login=@p0":"id=@p0")+" FOR UPDATE",login?Required("login").ToLowerInvariant():id).FirstOrDefault();
        if(user==null)return login?Error(Users.Wrong):Results.Unauthorized();
        id=(int)user["id"]!;
        var role=(string)user["role"]!;
        int wh=(int)user["warehouse_id"]!;
        int revision=(int)user["revision"]!;
        var attempts=db.Query("SELECT outcome FROM login_attempts WHERE user_id=@p0 ORDER BY id DESC LIMIT 3",id);
        int failures=attempts.TakeWhile(a=>a["outcome"]?.ToString()=="fail").Count();
        bool blocked=attempts.FirstOrDefault()?["outcome"]?.ToString()=="block";
        if(blocked){session.Clear();return Error(Users.Blocked);}
        if(login){
            Required("password");
            bool ok=Users.Verify(data.GetProperty("password").GetString()!,user["password_hash"]!.ToString()!) && solved;
            db.Run("INSERT INTO login_attempts(user_id,outcome) VALUES(@p0,@p1)",id,ok?"ok":"fail");
            if(!ok && failures>=2){
                db.Run("INSERT INTO login_attempts(user_id,outcome) VALUES(@p0,'block')",id);
                db.Run("UPDATE warehouse_users SET revision=revision+1 WHERE id=@p0",id);
            }
            db.Commit();
            if(!ok)return Error(failures>=2?Users.Blocked:Users.Wrong);
            session.Clear();
            session.SetInt32("warehouse-user",id);
            session.SetInt32("rev",revision);
            return Results.Ok();
        }
        if(session.GetInt32("rev")!=revision)return Results.Unauthorized();
        bool manager=role=="manager",admin=role=="admin",receiver=role=="operator";
        string scope=manager?"1=1":receiver?"v.created_by=@p0 AND v.warehouse_id=@p1":"v.warehouse_id=@p1";
        object result=new {ok=true};
        switch(action){
            case "packing" when !admin:
                result=Packing.List(db,role,id,wh);break;
            case "createPacking" when receiver:
                Packing.Create(db,id,wh,Number("request"),Number("product"),Number("quantity"));break;
            case "startPacking" or "deletePacking" or "finishPacking":
                return Packing.Change(db,id,wh,role,Number("order"),action);
            case "state":
                var warehouses=db.Query("SELECT * FROM warehouses WHERE @p0 OR id=@p1",manager||admin,wh);
                result=new {
                    role,wh,id,name=user["full_name"],warehouses,
                    users=admin?db.Query("SELECT id,login,full_name,role,warehouse_id,(SELECT outcome FROM login_attempts WHERE user_id=u.id ORDER BY id DESC LIMIT 1) outcome FROM warehouse_users u"):null,
                    attempts=admin?db.Query("SELECT login,happened,outcome FROM login_attempts JOIN warehouse_users ON user_id=warehouse_users.id ORDER BY login_attempts.id DESC LIMIT 50"):null,
                    drafts=receiver?db.Query("SELECT r.id,r.destination,r.tracking,r.customer_id,c.name,CAST(r.draft AS CHAR) AS entries FROM requests r JOIN customers c ON c.id=r.customer_id WHERE created_by=@p0 AND warehouse_id=@p1 AND draft IS NOT NULL",id,wh):null,
                    customers=receiver?db.Query("SELECT * FROM customers ORDER BY name"):null,
                    types=db.Query("SELECT * FROM cargo_types"),packs=db.Query("SELECT * FROM packaging"),
                    cargo=admin?null:db.Query("SELECT v.* FROM v_cargo v WHERE "+scope+" ORDER BY request_id DESC,seq",id,wh),
                    history=admin?null:db.Query(@"SELECT o.cargo_id,o.happened,o.action,u.full_name,s.code src,t.code dst,h.status FROM warehouse_operations o
                        JOIN v_cargo v ON v.id=o.cargo_id JOIN warehouse_users u ON u.id=o.actor JOIN status_history h ON h.operation_id=o.id
                        LEFT JOIN storage_places s ON s.id=o.source_id LEFT JOIN storage_places t ON t.id=o.target_id WHERE "+scope+" ORDER BY o.id DESC",id,wh),
                    places=manager||role=="keeper"?db.Query(@"SELECT p.id,p.code,z.name zone,z.warehouse_id,c.id cargo FROM storage_places p JOIN zones z ON z.id=p.zone_id
                    LEFT JOIN cargo_places c ON c.place_id=p.id WHERE @p0 OR z.warehouse_id=@p1",manager,wh):null,
                    load=manager?db.Query("SELECT * FROM v_load"):null,
                    norms=manager?db.Query("SELECT n.*,i.name,i.unit,i.rate,t.name kind FROM cargo_cost_norms n JOIN cost_items i ON i.id=n.item_id JOIN cargo_types t ON t.id=n.type_id ORDER BY n.type_id,n.item_id"):null
                };
                break;
            case "import" when receiver: db.Import();break;
            case "customer" when receiver:
                string key=Guid.NewGuid().ToString("N");
                db.Run("INSERT INTO customers(id,name,phone,inn,address) VALUES(@p0,@p1,@p2,@p3,@p4)",key,Required("name"),Required("phone"),Field("inn"),Field("address"));
                result=new {key};break;
            case "delete" when receiver:
                db.Run("DELETE FROM requests WHERE id=@p0 AND created_by=@p1 AND warehouse_id=@p2 AND draft IS NOT NULL",Number("draft"),id,wh);
                break;
            case "draft" when receiver:
            case "receive" when receiver:
                string tracking="ГР-"+Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6));
                long req=Number("draft");
                string? draft=action=="draft"?data.GetProperty("lines").GetRawText():null;
                if(req==0)
                    req=db.Run("INSERT INTO requests(tracking,customer_id,warehouse_id,destination,created_by,draft) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",tracking,Required("customer"),wh,Required("destination"),id,draft);
                else {
                    var existing=db.Query("SELECT tracking FROM requests WHERE id=@p0 AND created_by=@p1 AND warehouse_id=@p2 AND draft IS NOT NULL FOR UPDATE",req,id,wh).FirstOrDefault();
                    if(existing==null)return Error("Черновик уже обработан или удалён");
                    tracking=(string)existing["tracking"]!;
                    db.Run("UPDATE requests SET customer_id=@p0,destination=@p1,draft=@p2,created_at=NOW() WHERE id=@p3",Required("customer"),Required("destination"),draft,req);
                }
                if(action=="draft")break;
                int seq=0;
                foreach(var line in data.GetProperty("lines").EnumerateArray()){
                    string Value(string key)=>line.GetProperty(key).ToString().Trim();
                    if(Value("description")==""||++seq>100)return Error("Проверьте описание и количество мест");
                    db.Run("CALL add_place(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)",req,seq,Value("type"),Value("description"),Value("pack"),Value("l"),Value("w"),Value("h"),Value("kg"));
                }
                if(seq==0)return Error("Добавьте грузовое место");
                result=new {tracking,total=db.Query("CALL request_total(@p0)",req)[0]["total"]};break;
            case "move" when role=="keeper":
                if(Field("operation") is "На погрузку" or "Отгрузка")
                    Packing.CheckLoading(db,Number("cargo"),wh);
                db.Run("CALL move_cargo(@p0,@p1,@p2,@p3,@p4)",Number("cargo"),id,Number("place"),Required("operation"),Number("version"));break;
            case "place" when manager:
                db.Run("INSERT INTO zones(warehouse_id,name) VALUES(@p0,@p1) ON DUPLICATE KEY UPDATE name=name",Number("wh"),Required("zone"));
                db.Run("INSERT INTO storage_places(zone_id,code) SELECT id,@p0 FROM zones WHERE warehouse_id=@p1 AND name=@p2",Required("code"),Number("wh"),Field("zone"));break;
            case "norm" when manager:
                db.Run("UPDATE cost_items SET rate=@p0 WHERE id=@p1",Required("rate"),Number("item"));
                db.Run("UPDATE cargo_cost_norms SET qty=@p0 WHERE type_id=@p1 AND item_id=@p2",Required("qty"),Number("type"),Number("item"));break;
            case "user" when admin:
                int target=Number("id");
                if(target==id)return Error("Используйте другую учётную запись администратора");
                string username=Required("login").ToLowerInvariant(),password=Field("password");
                if(!Regex.IsMatch(username,"^[a-z0-9_-]{4,64}$"))return Error("Логин от 4 до 64 латинских букв, цифр, _ или -");
                if((target==0||password.Length>0)&&password.Length<8)return Error("Минимум 8 символов пароля");
                var hash=password.Length>0?Users.Hash(password):null;
                if(target==0)db.Run("INSERT INTO warehouse_users(login,password_hash,full_name,role,warehouse_id) VALUES(@p0,@p1,@p2,@p3,@p4)",username,hash,Required("name"),Required("role"),Number("wh"));
                else {
                    db.Run("UPDATE warehouse_users SET login=@p0,password_hash=coalesce(@p1,password_hash),full_name=@p2,role=@p3,warehouse_id=@p4,revision=revision+1 WHERE id=@p5",username,hash,Required("name"),Required("role"),Number("wh"),target);
                    if(Field("unlock")=="on")db.Run("INSERT INTO login_attempts(user_id,outcome) VALUES(@p0,'unlock')",target);
                }
                break;
            default:return Results.StatusCode(403);
        }
        db.Commit();
        return Results.Ok(result);
    }
    catch(ArgumentException e){return Error(e.Message);}
    catch(MySqlException e){
        return Error(e.Number switch{1062=>"Такой логин или код уже есть, либо место занято.",1644=>e.Message,0=>"Проверьте подключение к MySQL.",_=>"Проверьте значения полей. Код MySQL "+e.Number});
    }
    catch(Exception e) when(e is InvalidOperationException or KeyNotFoundException){return Error("Проверьте данные формы");}
}


}