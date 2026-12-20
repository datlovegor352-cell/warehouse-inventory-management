using MySqlConnector;
using System.Text.Json;
using Row=System.Collections.Generic.Dictionary<string,object?>;
public sealed class WarehouseDb : IDisposable
{
    readonly MySqlConnection connection;
    readonly MySqlTransaction transaction;
    public WarehouseDb()
    {
        connection=global::Database.Open();
        transaction=connection.BeginTransaction(System.Data.IsolationLevel.ReadCommitted);
    }
    MySqlCommand Command(string sql,object?[] args)
    {
        var cmd=new MySqlCommand(sql,connection,transaction);
        for(int i=0;i<args.Length;i++)cmd.Parameters.AddWithValue("@p"+i,args[i]??DBNull.Value);
        return cmd;
    }
    public long Run(string sql,params object?[] args)
    {
        using var cmd=Command(sql,args);
        cmd.ExecuteNonQuery();
        return cmd.LastInsertedId;
    }
    public List<Row> Query(string sql,params object?[] args)
    {
        using var cmd=Command(sql,args);
        using var reader=cmd.ExecuteReader();
        var rows=new List<Row>();
        while(reader.Read()){
            var row=new Row();
            for(int i=0;i<reader.FieldCount;i++)
                row[reader.GetName(i)]=reader.IsDBNull(i)?null:reader.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }
    public void Commit()=>transaction.Commit();
    public void Dispose(){transaction.Dispose();connection.Dispose();}
    public void Import()=>global::Database.ImportCustomers(connection,"customers.json");
}
