public static class Packing
{
    // Warehouse identity comes from the accepted request, never from a matching users.id.
    public static object List(WarehouseDb db,string role,int actor,int warehouse)
    {
        string scope=role switch {
            "manager"=>"TRUE",
            "operator"=>"r.warehouse_id=@p0 AND r.created_by=@p1",
            "keeper"=>"r.warehouse_id=@p0",
            _=>"FALSE"
        };
        var orders=db.Query($"""
            SELECT o.id,r.id request_id,r.tracking,w.name warehouse,v.customer,v.status,v.total,
                   l.quantity,p.name product,p.material_cost,p.operation_cost,
                   d.id document,d.launch_date,d.department
            FROM orders o JOIN requests r ON r.id=o.request_id
            JOIN warehouses w ON w.id=r.warehouse_id JOIN v_order_cost v ON v.id=o.id
            JOIN order_lines l ON l.order_id=o.id JOIN v_product_cost p ON p.id=l.product_id
            LEFT JOIN production_orders d ON d.order_id=o.id
            WHERE {scope} ORDER BY o.id DESC
            """,warehouse,actor);
        return new {orders,products=db.Query("SELECT * FROM v_product_cost ORDER BY id")};
    }

    public static void Create(WarehouseDb db,int actor,int warehouse,int request,int product,int quantity)
    {
        if(quantity<=0)throw new ArgumentException("Укажите положительное целое количество изделий.");
        var rows=db.Query("""
            SELECT customer_id FROM requests
            WHERE id=@p0 AND warehouse_id=@p1 AND created_by=@p2 AND draft IS NULL FOR UPDATE
            """,request,warehouse,actor);
        if(rows.Count==0)throw new ArgumentException("Выберите свою принятую заявку.");
        if(db.Query("SELECT id FROM orders WHERE request_id=@p0",request).Count>0)
            throw new ArgumentException("Для этой заявки уже есть заказ.");
        var places=db.Query("SELECT status FROM v_cargo WHERE request_id=@p0",request);
        if(places.Count==0||places.Any(p=>p["status"] is "Отгружено" or "Зона погрузки"))
            throw new ArgumentException("Груз недоступен для подготовки.");
        var order=db.Run("INSERT INTO orders(customer_id,request_id) VALUES(@p0,@p1)",rows[0]["customer_id"],request);
        db.Run("INSERT INTO order_lines(order_id,product_id,quantity) VALUES(@p0,@p1,@p2)",order,product,quantity);
    }

    public static IResult Change(WarehouseDb db,int actor,int warehouse,string role,int order,string action)
    {
        var row=db.Query("""
            SELECT o.status,r.created_by FROM orders o JOIN requests r ON r.id=o.request_id
            WHERE o.id=@p0 AND r.warehouse_id=@p1 FOR UPDATE
            """,order,warehouse).SingleOrDefault();
        if(row==null)return Results.StatusCode(403);
        if(action=="finishPacking"){
            if(role!="keeper")return Results.StatusCode(403);
            if(row["status"] is not "В производстве")throw new ArgumentException("Заказ не находится в работе.");
            db.Run("CALL sp_change_status(@p0,'Завершён')",order);
        }else{
            if(role!="operator"||Convert.ToInt32(row["created_by"])!=actor)return Results.StatusCode(403);
            if(row["status"] is not "Новый")throw new ArgumentException("Заказ уже передан в работу.");
            if(action=="deletePacking")db.Run("DELETE FROM orders WHERE id=@p0",order);
            else{
                db.Run("CALL sp_change_status(@p0,'В производстве')",order);
                db.Run("UPDATE production_orders SET department='Участок подготовки и упаковки' WHERE order_id=@p0",order);
            }
        }
        db.Commit();
        return Results.Ok(new {ok=true});
    }

    public static void CheckLoading(WarehouseDb db,int cargo,int warehouse)
    {
        var req=db.Query("""
            SELECT r.id FROM requests r JOIN cargo_places c ON c.request_id=r.id
            WHERE c.id=@p0 AND r.warehouse_id=@p1 FOR UPDATE
            """,cargo,warehouse).SingleOrDefault();
        if(req==null)throw new ArgumentException("Груз недоступен.");
        if(db.Query("SELECT id FROM orders WHERE request_id=@p0 AND status<>'Завершён'",req["id"]).Count>0)
            throw new ArgumentException("Сначала завершите подготовку и упаковку.");
    }
}
