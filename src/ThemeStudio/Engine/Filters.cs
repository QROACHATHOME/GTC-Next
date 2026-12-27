using SkiaSharp;

namespace ThemeStudio.Engine;

public record FilterDef(string Name, string Hint, double Min, double Max, double Default, string? B = null, double BDefault = 0, string? C = null, double CDefault = 0, bool Color = false);

public static class Filters
{
    // The HyperSpin 2 filter set, plus a few that are useful on game footage.
    public static readonly FilterDef[] All = {
        new("Blur","Radius",0,60,8), new("Pixelate","Block size",0,80,12), new("Grayscale","Amount",0,1,1),
        new("Old Film","Amount",0,1,.7), new("CRT","Amount",0,1,.7), new("Tilt Shift","Blur",0,30,10,"Focus height",.5,"Focus size",.25),
        new("RGB Split","Offset",0,40,6), new("Adjustment","Brightness",-1,1,0,"Contrast",0,"Saturation",0),
        new("Bloom","Strength",0,3,1,"Threshold",.5,"Size",10), new("Outline","Thickness",0,20,3,Color:true),
        new("Shadow","Blur",0,40,8,"Offset X",6,"Offset Y",6,Color:true), new("Glow","Size",0,60,16,Color:true),
        new("Flag","Amplitude",0,3,1,"Speed",1), new("Ripple","Amplitude",0,3,1,"Speed",1),
        new("Hue","Degrees",-180,180,60), new("Vignette","Amount",0,1.5,.7), new("Color Replace","Tolerance",0,1,.4,"New hue",120,Color:true),
        new("Chroma Key","Tolerance",0,1,.3,"Softness",.1,Color:true), new("Film Grain","Amount",0,1,.3), new("Scanlines","Amount",0,1,.5),
        new("ASCII","Cell size",2,30,8), new("Cross Hatch","Spacing",2,20,6)
    };
    public static FilterDef Get(string n) => All.FirstOrDefault(f => f.Name == n) ?? All[0];

    const string Head = "uniform shader img; uniform float2 size; uniform float t; uniform float a; uniform float b; uniform float c; uniform float4 col; uniform float k;" +
        "float h21(float2 p){p=fract(p*float2(123.34,456.21));p+=dot(p,p+45.32);return fract(p.x*p.y);} float lum(half4 q){return dot(q.rgb,half3(.299,.587,.114));}";
    static readonly Dictionary<string, string> Src = new()
    {
        ["Pixelate"] = "half4 main(float2 p){float s=max(1.0,a*k);float2 q=(floor(p/s)+.5)*s;return (img.eval(q)*2.0+img.eval(q+s*.25)+img.eval(q-s*.25))*.25;}",
        ["Grayscale"] = "half4 main(float2 p){half4 q=img.eval(p);return half4(mix(q.rgb,half3(lum(q)),a),q.a);}",
        ["Old Film"] = "half4 main(float2 p){float f=floor(t*18.0);p.y+=(h21(float2(f,3.0))-.5)*4.0*a*k;half4 q=img.eval(p);half3 s=lum(q)*half3(1.12,.95,.72);half3 r=mix(q.rgb,s,a);r*=1.0-a*.18*h21(float2(f,1.0));r+=(h21(p+f*7.0)-.5)*.16*a*q.a;float lx=h21(float2(floor(t*6.0),9.0))*size.x;if(abs(p.x-lx)<.8*k)r+=.25*a*q.a;return half4(clamp(r,half3(0),half3(q.a)),q.a);}",
        ["CRT"] = "half4 main(float2 p){float2 u=p/size*2.0-1.0;u*=1.0+a*.05*dot(u.yx,u.yx);float2 q=(u*.5+.5)*size;half4 o=img.eval(q);o.r=img.eval(q+float2(1.2*a*k,0)).r;o.b=img.eval(q-float2(1.2*a*k,0)).b;float s=.5+.5*sin(q.y*3.14159/(1.5*k));half3 r=o.rgb*(1.0-a*.38*s);r*=1.0+a*.12;r*=1.0-a*.25*dot(u,u)*.5;return half4(min(r,half3(o.a)),o.a);}",
        ["RGB Split"] = "half4 main(float2 p){half4 q=img.eval(p);half4 l=img.eval(p+float2(a*k,0));half4 r=img.eval(p-float2(a*k,0));return half4(l.r,q.g,r.b,max(q.a,max(l.a,r.a)));}",
        ["Adjustment"] = "half4 main(float2 p){half4 q=img.eval(p);if(q.a<=0.0)return q;half3 r=q.rgb/q.a;r+=a;r=(r-.5)*(1.0+b)+.5;half g=dot(r,half3(.299,.587,.114));r=mix(half3(g),r,1.0+c);return half4(clamp(r,half3(0),half3(1))*q.a,q.a);}",
        ["Bright"] = "half4 main(float2 p){half4 q=img.eval(p);return q*smoothstep(b,b+.25,lum(q));}",
        ["Flag"] = "half4 main(float2 p){float w=p.x/size.x;float y=sin(w*11.0-t*6.0*b)*a*k*14.0*(.25+w);float x=cos(p.y/size.y*6.0-t*4.0*b)*a*k*5.0;half4 q=img.eval(p+float2(x,y));float s=1.0+cos(w*11.0-t*6.0*b)*a*.22;return half4(min(q.rgb*s,half3(q.a)),q.a);}",
        ["Ripple"] = "half4 main(float2 p){float2 d=p-size*.5;float r=length(d)/k;float2 n=d/max(1.0,length(d));return img.eval(p+n*sin(r*.06-t*8.0*b)*a*k*10.0);}",
        ["Vignette"] = "half4 main(float2 p){half4 q=img.eval(p);float2 u=p/size-.5;return half4(q.rgb*clamp(1.0-a*2.2*dot(u,u),0.0,1.0),q.a);}",
        ["Color Replace"] = "half3 hue(float h){return clamp(abs(fract(h+half3(0,.6667,.3333))*6.0-3.0)-1.0,0.0,1.0);} half4 main(float2 p){half4 q=img.eval(p);if(q.a<=0.0)return q;half3 r=q.rgb/q.a;float d=distance(r,col.rgb)/1.732;float m=1.0-smoothstep(a*.7,a,d);float v=max(r.r,max(r.g,r.b));return half4(mix(r,hue(b/360.0)*v,m)*q.a,q.a);}",
        ["Chroma Key"] = "half4 main(float2 p){half4 q=img.eval(p);if(q.a<=0.0)return q;half3 r=q.rgb/q.a;float2 cc=float2(-.169*r.r-.331*r.g+.5*r.b,.5*r.r-.419*r.g-.081*r.b);float2 kc=float2(-.169*col.r-.331*col.g+.5*col.b,.5*col.r-.419*col.g-.081*col.b);return q*smoothstep(a*.5,a*.5+max(b*.5,.001),distance(cc,kc));}",
        ["Film Grain"] = "half4 main(float2 p){half4 q=img.eval(p);float n=(h21(floor(p/k)+floor(t*24.0)*3.7)-.5)*a*.5;return half4(clamp(q.rgb+n*q.a,half3(0),half3(q.a)),q.a);}",
        ["Scanlines"] = "half4 main(float2 p){half4 q=img.eval(p);return half4(q.rgb*(1.0-a*step(.5,fract(p.y/(3.0*k)))),q.a);}",
        ["ASCII"] = "half4 main(float2 p){float s=max(2.0,a*k);float2 cell=floor(p/s);half4 q=img.eval((cell+.5)*s);float2 f=fract(p/s)*5.0;float g=lum(q)/max(q.a,.001);float n=h21(floor(f)+floor(g*8.0)*13.0);float on=step(1.0-g*1.1,n)*step(.4,f.x)*step(.4,f.y);return half4(q.rgb*(.18+.95*on),q.a);}",
        ["Cross Hatch"] = "half4 main(float2 p){half4 q=img.eval(p);float l=lum(q);float s=a*k;float w=k;float o=1.0;if(l<.8&&mod(p.x+p.y,s)<w)o=0.0;if(l<.55&&mod(p.x-p.y,s)<w)o=0.0;if(l<.35&&mod(p.x+p.y-s*.5,s)<w)o=0.0;return half4(mix(q.rgb*.25,half3(q.a),o),q.a);}"
    };
    [ThreadStatic] static Dictionary<string, SKRuntimeEffect>? _fx;
    static SKRuntimeEffect Effect(string n)
    {
        _fx ??= new();
        if (_fx.TryGetValue(n, out var e)) return e;
        e = SKRuntimeEffect.CreateShader(Head + Src[n], out var err) ?? throw new InvalidOperationException($"Filter {n}: {err}");
        return _fx[n] = e;
    }
    public static IEnumerable<string> ShaderNames => Src.Keys;
    public static void CompileAll() { foreach (var n in Src.Keys) Effect(n); }

    /// <summary>Applies one filter to img. k is output pixels per design unit, so a filter looks the same at any resolution.</summary>
    public static void Draw(SKCanvas cv, SKImage img, FilterFx f, double t, float k)
    {
        using var paint = new SKPaint();
        var color = SKColor.TryParse(f.Color, out var pc) ? pc : SKColors.Black;
        float a = (float)f.Amount;
        switch (f.Type)
        {
            case "Blur": using (var fl = SKImageFilter.CreateBlur(a * k, a * k)) { paint.ImageFilter = fl; cv.DrawImage(img, 0, 0, paint); } return;
            case "Hue": using (var cf = SKColorFilter.CreateColorMatrix(HueMatrix(a))) { paint.ColorFilter = cf; cv.DrawImage(img, 0, 0, paint); } return;
            case "Shadow":
                using (var fl = SKImageFilter.CreateDropShadow((float)f.B * k, (float)f.C * k, a * k / 2, a * k / 2, color)) { paint.ImageFilter = fl; cv.DrawImage(img, 0, 0, paint); }
                return;
            case "Glow":
                using (var fl = SKImageFilter.CreateDropShadowOnly(0, 0, a * k / 2, a * k / 2, color)) { paint.ImageFilter = fl; cv.DrawImage(img, 0, 0, paint); cv.DrawImage(img, 0, 0, paint); }
                cv.DrawImage(img, 0, 0); return;
            case "Outline":
                using (var dil = SKImageFilter.CreateDilate(Math.Max(0, a * k), Math.Max(0, a * k)))
                using (var cf = SKColorFilter.CreateBlendMode(color, SKBlendMode.SrcIn))
                using (var fl = SKImageFilter.CreateColorFilter(cf, dil)) { paint.ImageFilter = fl; cv.DrawImage(img, 0, 0, paint); }
                cv.DrawImage(img, 0, 0); return;
            case "Tilt Shift":
                {
                    using var fl = SKImageFilter.CreateBlur(a * k, a * k); paint.ImageFilter = fl; cv.DrawImage(img, 0, 0, paint);
                    float c = (float)f.B * img.Height, s = Math.Max(.02f, (float)f.C) * img.Height;
                    using var layer = new SKPaint(); cv.SaveLayer(layer); cv.DrawImage(img, 0, 0);
                    using var g = SKShader.CreateLinearGradient(new(0, c - s), new(0, c + s), new[] { SKColors.Transparent, SKColors.Black, SKColors.Black, SKColors.Transparent }, new[] { 0f, .35f, .65f, 1f }, SKShaderTileMode.Clamp);
                    using var mp = new SKPaint { Shader = g, BlendMode = SKBlendMode.DstIn }; cv.DrawRect(0, 0, img.Width, img.Height, mp); cv.Restore(); return;
                }
            case "Bloom":
                cv.DrawImage(img, 0, 0);
                using (var sh = Shader("Bright", img, f, t, k, color)) using (var fl = SKImageFilter.CreateBlur((float)f.C * k, (float)f.C * k))
                {
                    using var lp = new SKPaint { ImageFilter = fl, BlendMode = SKBlendMode.Plus, Color = SKColors.White.WithAlpha((byte)Math.Clamp(a * 255, 0, 255)) };
                    paint.Shader = sh;
                    for (float left = a; left > 0; left -= 1)
                    {
                        lp.Color = SKColors.White.WithAlpha((byte)(Math.Min(1, left) * 255));
                        cv.SaveLayer(lp); cv.DrawRect(0, 0, img.Width, img.Height, paint); cv.Restore();
                    }
                }
                return;
        }
        if (!Src.ContainsKey(f.Type)) { cv.DrawImage(img, 0, 0); return; }
        using var shader = Shader(f.Type, img, f, t, k, color);
        paint.Shader = shader; paint.BlendMode = SKBlendMode.Src;
        cv.DrawRect(0, 0, img.Width, img.Height, paint);
    }
    static SKShader Shader(string name, SKImage img, FilterFx f, double t, float k, SKColor c)
    {
        using var child = img.ToShader(SKShaderTileMode.Decal, SKShaderTileMode.Decal, new SKSamplingOptions(SKFilterMode.Linear));
        var e = Effect(name);
        var u = new SKRuntimeEffectUniforms(e)
        {
            ["size"] = new[] { (float)img.Width, img.Height }, ["t"] = (float)t, ["a"] = (float)f.Amount, ["b"] = (float)f.B, ["c"] = (float)f.C,
            ["col"] = new[] { c.Red / 255f, c.Green / 255f, c.Blue / 255f, 1f }, ["k"] = k
        };
        var ch = new SKRuntimeEffectChildren(e) { ["img"] = child };
        return e.ToShader(u, ch);
    }
    static float[] HueMatrix(float deg)
    {
        double r = deg * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r); float F(double v) => (float)v;
        return new[] {
            F(.213+c*.787-s*.213),F(.715-c*.715-s*.715),F(.072-c*.072+s*.928),0,0,
            F(.213-c*.213+s*.143),F(.715+c*.285+s*.140),F(.072-c*.072-s*.283),0,0,
            F(.213-c*.213-s*.787),F(.715-c*.715+s*.715),F(.072+c*.928+s*.072),0,0, 0,0,0,1,0 };
    }
}
