using Microsoft.Extensions.Caching.Memory;
using System.Security.Cryptography;
using System.Text.Json;

public static class LoginPuzzle
{
    private static readonly object Gate=new();
    private sealed record Challenge(int[] Ids,int[] Layout);

    public static object Issue(HttpContext context)
    {
        var session=context.Session;
        var cache=context.RequestServices.GetRequiredService<IMemoryCache>();
        context.Response.Headers.CacheControl="no-store";
        lock(Gate){
            var key=session.GetString("challenge")??Guid.NewGuid().ToString();
            session.SetString("challenge",key);
            int[] layout;
            do {
                layout=[0,1,2,3];
                RandomNumberGenerator.Shuffle(layout.AsSpan());
            } while(layout.SequenceEqual(new[]{0,1,2,3})||string.Concat(layout)==session.GetString("lastLayout"));
            session.SetString("lastLayout",string.Concat(layout));
            var ids=new HashSet<int>();
            while(ids.Count<4)ids.Add(RandomNumberGenerator.GetInt32(1_000_000_000));
            var challenge=new Challenge(ids.ToArray(),layout);
            cache.Set(key,challenge,TimeSpan.FromMinutes(5));
            return new {pieces=layout.Select((source,i)=>new {id=challenge.Ids[i],source}).ToArray()};
        }
    }

    public static int[] Read(JsonElement data)
    {
        if(!data.TryGetProperty("pieces",out var items)||items.ValueKind!=JsonValueKind.Array||items.GetArrayLength()!=4)return [];
        return items.EnumerateArray().Select(x=>x.ValueKind==JsonValueKind.Number&&x.TryGetInt32(out int id)?id:-1).ToArray();
    }

    public static bool Consume(HttpContext context,int[]? pieces)
    {
        var key=context.Session.GetString("challenge");
        if(key==null)return false;
        var cache=context.RequestServices.GetRequiredService<IMemoryCache>();
        lock(Gate){
            if(!cache.TryGetValue<Challenge>(key,out var challenge)||challenge==null)return false;
            cache.Remove(key);
            if(pieces is not {Length:4}||pieces.Distinct().Count()!=4)return false;
            for(int i=0;i<4;i++){
                int pos=Array.IndexOf(challenge.Ids,pieces[i]);
                if(pos<0||challenge.Layout[pos]!=i)return false;
            }
            return true;
        }
    }
}
