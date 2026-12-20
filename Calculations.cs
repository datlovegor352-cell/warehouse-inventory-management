using MySqlConnector;

public static class Calculations
{
    public static decimal OrderTotal(MySqlConnection c, int orderId)
    {
        const string sql = """
            SELECT SUM(l.quantity * (p.material_cost + p.operation_cost))
            FROM order_lines l JOIN v_product_cost p ON p.id=l.product_id
            WHERE l.order_id=@order
            """;
        using var cmd = Database.Cmd(c,sql,("@order",orderId));
        var raw = cmd.ExecuteScalar();
        if (raw is null or DBNull) throw new ArgumentException("Заказ не найден.");
        return Math.Round(Convert.ToDecimal(raw),2,MidpointRounding.AwayFromZero);
    }
}
