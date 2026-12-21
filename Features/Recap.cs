using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Text.Json.Nodes;
using Beg1nnnerOS.Core;

namespace Beg1nnnerOS.Features;

public static class Recap
{
    public static void Save(JsonObject s)
    {
        var dir=Path.Combine(Config.Profile,"recaps");
        Directory.CreateDirectory(dir);
        var name=Path.Combine(dir,$"Stream-{(long)s.Num("started")}.png");
        var tmp=name+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllBytes(tmp,Render(s));
            File.Move(tmp,name,true);
        } finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }

    public static byte[] Render(JsonObject s)
    {
        using var bitmap=new Bitmap(1600,900);
        using var g=Graphics.FromImage(bitmap);
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var bg=new LinearGradientBrush(new Rectangle(0,0,1600,900),
            Color.FromArgb(15,21,40),Color.FromArgb(53,37,96),28f);
        g.FillRectangle(bg,0,0,1600,900);
        using var mint=new SolidBrush(Color.FromArgb(118,238,202));
        using var muted=new SolidBrush(Color.FromArgb(199,195,234));
        using var rule=new Pen(Color.FromArgb(65,255,255,255),2);
        using var fmt=new StringFormat{Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap};
        void Line(string text,int x,int y,int size,int width,Brush color)
        {
            using var font=new Font("Segoe UI",size,FontStyle.Bold,GraphicsUnit.Pixel);
            g.DrawString(text,font,color,new RectangleF(x,y,width,size*1.6f),fmt);
        }
        var start=DateTimeOffset.FromUnixTimeSeconds((long)s.Num("started")).LocalDateTime;
        var minutes=Math.Max(0,s.Int("duration")/60);
        Line("BEG1NNNEROS     /     STREAM RECAP",80,60,29,960,mint);
        Line(start.ToString("dd.MM.yyyy   HH:mm"),1180,60,29,350,muted);
        Line(s.Str("title").Length>0?s.Str("title"):"Итоги эфира",75,125,64,1450,Brushes.White);
        Line($"{minutes/60} ч {minutes%60} мин     {s.Str("category")}",80,227,32,1440,muted);
        g.DrawLine(rule,80,310,1520,310);
        string[] labels={"Пик зрителей","Средний онлайн","Участники чата","Сообщения","Новые фолловеры","Заказы музыки"};
        string[] keys={"peak","avg","chatters","messages","follows","orders"};
        for(var i=0;i<keys.Length;i++){
            int x=80+i%3*495,y=340+i/3*160;
            Line(labels[i],x,y,30,460,muted);
            Line(s.Int(keys[i]).ToString("N0"),x,y+40,64,460,i%3==0?mint:Brushes.White);
        }
        g.DrawLine(rule,80,685,1520,685);
        Line("ТРЕК ЭФИРА",80,729,25,400,mint);
        Line(s["top_tracks"] is JsonArray a && a.Count>0?a[0].ToString():"Нет сыгранных заказов",80,777,42,1440,Brushes.White);
        using var output=new MemoryStream();
        bitmap.Save(output,ImageFormat.Png);
        return output.ToArray();
    }
}
