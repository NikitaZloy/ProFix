using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace ProFix.Setup;

public sealed class WinterScene : Canvas
{
    private const double W = 278, H = 438;
    private readonly Storyboard _snow = new();
    public bool MotionEnabled { get; set; } = true;

    public WinterScene()
    {
        UseLayoutRounding = false;
        SnapsToDevicePixels = false;
        SizeChanged += (_, _) => Clip = new RectangleGeometry(new Rect(RenderSize), 17, 17);
        var sky = new DrawingGroup();
        using (var dc = sky.Open()) DrawLandscape(dc);
        sky.Freeze();
        Background = new DrawingBrush(sky) { Stretch = Stretch.Fill };
        AddSnow();
        Loaded += (_, _) => {
            if (MotionEnabled && SystemParameters.ClientAreaAnimation) _snow.Begin(this, true);
        };
        Unloaded += (_, _) => _snow.Remove(this);
    }

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static SolidColorBrush Ink(string hex) => new(C(hex));
    private static void DrawLandscape(DrawingContext dc)
    {
        dc.PushClip(new RectangleGeometry(new Rect(0,0,W,H),17,17));
        var sky = new LinearGradientBrush { StartPoint = new Point(.12,0), EndPoint = new Point(.86,1) };
        sky.GradientStops.Add(new GradientStop(C("#151D40"),0));
        sky.GradientStops.Add(new GradientStop(C("#323767"),.46));
        sky.GradientStops.Add(new GradientStop(C("#28698B"),.83));
        sky.GradientStops.Add(new GradientStop(C("#ACC6EE"),1));
        dc.DrawRectangle(sky,null,new Rect(0,0,W,H));
        void Glow(double x,double y,double w,double h,string color) {
            var c=C(color);
            dc.DrawEllipse(new RadialGradientBrush(c,Color.FromArgb(0,c.R,c.G,c.B)),null,new Point(x,y),w,h);
        }
        void Shape(string path,string color) => dc.DrawGeometry(Ink(color),null,Geometry.Parse(path));
        Glow(0,197,173,189,"#8A7253C8");
        Glow(249,125,133,180,"#7F2287B7");
        Glow(140,337,199,97,"#AD74E8F0");
        Glow(135,149,109,106,"#8240B3FA");
        var random = new Random(87);
        for(int i=0;i<105;i++){
            double x=random.NextDouble()*W,y=random.NextDouble()*337;
            if(x>53 && x<225 && y>95 && y<279) continue;
            double radius=.3+random.NextDouble()*.77;
            dc.DrawEllipse(Ink(i%3==0?"#BFE9FBFF":"#789ED4FF"),null,new Point(x,y),radius,radius);
        }
        void Spark(double x,double y,double r) {
            Glow(x,y,r*3,r*3,"#677FEBFF");
            dc.PushTransform(new TranslateTransform(x,y));
            dc.PushTransform(new ScaleTransform(r/5,r/5));
            Shape("M0,-6 Q.7,-.9 4.7,0 Q.7,.7 0,6 Q-.6,.7 -4.7,0 Q-.6,-.9 0,-6Z","#E4F6FFFF");
            dc.Pop(); dc.Pop();
        }
        Spark(46,114,4); Spark(237,174,4.3); Spark(209,80,3.8); Spark(60,292,3); Spark(193,307,3);
        Shape("M-4,350 L26,318 46,333 87,298 119,328 144,315 171,336 213,285 243,310 254,304 283,328 V443 H-4Z","#849FCE");
        Shape("M-4,351 L26,318 46,333 87,298 119,328 144,315 171,336 213,285 243,310 254,304 283,328 L261,319 253,313 244,323 230,309 226,314 213,294 202,316 199,311 181,338 167,348 144,323 136,332 133,327 115,341 88,306 74,325 72,317 49,341 27,326Z","#D4E9FD");
        Shape("M-3,346 L31,327 60,350 86,324 135,354 175,330 205,345 247,316 286,334 V445 H-3Z","#46648D");
        Shape("M-5,355 Q60,341 140,366 Q206,379 285,343 V445 H-5Z","#B4D1ED");
        void Tree(double x,double y,double size,string color) {
            dc.PushTransform(new TranslateTransform(x,y));
            dc.PushTransform(new ScaleTransform(size/60,size/60));
            Shape("M-1.6,0 V-8 L-16,-7 -9,-16 -13,-15 -6,-26 -10,-25 -4,-36 -7,-35 0,-60 7,-35 4,-36 10,-25 6,-26 13,-15 9,-16 16,-7 1.6,-8 V0Z",color);
            Shape("M0,-60 L7,-35 2,-40 0,-44 -4,-38 -7,-35Z M-10,-25 -4,-36 -1,-36 -6,-28Z M4,-36 10,-25 5,-29 2,-35Z M-13,-15 -6,-26 -5,-23 -9,-17Z M13,-15 6,-26 6,-22 9,-17Z M-16,-7 -9,-16 -8,-14 -11,-9Z","#B5D9F3FF");
            dc.Pop(); dc.Pop();
        }
        for(int i=0;i<32;i++){
            double x=i*9.1;
            Tree(x,354+16*Math.Sin(x/77)+random.NextDouble()*5,17+random.NextDouble()*29,"#365379");
        }
        Shape("M-4,347 C86,344 123,406 283,344 V442 H-4Z","#D9EAFE");
        Shape("M-4,365 C115,399 170,349 284,359 V441 H-4Z","#8EB1DC");
        Tree(16,383,101,"#162F53"); Tree(53,379,70,"#21456A"); Tree(80,383,43,"#325D85");
        Tree(268,377,86,"#1C3C61"); Tree(238,394,72,"#163356"); Tree(211,379,49,"#27557C");
        Shape("M-4,368 C81,359 150,433 283,363 V444 H-4Z","#F0F7FF");
        Shape("M-4,385 C98,373 133,429 284,379 V442 H-4Z","#A5C3E8");
        Shape("M-4,424 Q166,360 283,395 V444 H-4Z","#CBDEFA");
        Tree(5,438,87,"#112845"); Tree(36,436,55,"#1C4067"); Tree(270,437,70,"#183557");
        Tree(248,449,53,"#255079");
        var wire = new Pen(Ink("#9D9FBCD9"),1.15);
        dc.DrawGeometry(null,wire,Geometry.Parse("M-2,14 Q139,67 280,9"));
        string[] colors = ["#9AEAFF","#B6ACFF","#FFABBC","#FFCF89","#79F6E2","#9ACBFF","#FFA8DA","#B19CFF","#7FF0E9"];
        for(int i=0;i<colors.Length;i++){
            double t=(i+.55)/colors.Length,x=-2+280*t+2*t*t,y=14+106*t-111*t*t;
            double length= i is 1 or 7 ? 27:6;
            dc.DrawLine(wire,new Point(x,y),new Point(x,y+length));
            var color=C(colors[i]); double radius=length>10?9.3:3.15;
            var center=new Point(x,y+length+radius);
            Glow(x,center.Y,13+radius,14+radius,"#60"+colors[i][1..]);
            dc.DrawRoundedRectangle(Ink("#AABAE1"),null,new Rect(x-1.9,y+length-2,3.8,4),1,1);
            var bauble=new RadialGradientBrush(color,Color.FromRgb((byte)(color.R*.52),(byte)(color.G*.52),(byte)(color.B*.68))) {
                GradientOrigin=new Point(.29,.2),Center=new Point(.4,.36),RadiusX=.68,RadiusY=.68};
            dc.DrawEllipse(bauble,null,center,radius,radius);
            dc.DrawEllipse(Ink("#CEFFFFFF"),null,new Point(x-radius*.3,center.Y-radius*.4),radius*.19,radius*.14);
        }
        dc.DrawRoundedRectangle(null,new Pen(Ink("#657EB6E4"),1),new Rect(.5,.5,W-1,H-1),16.5,16.5);
        dc.Pop();
    }

    private void AddSnow()
    {
        var random=new Random(412);
        for (int i=0;i<42;i++)
        {
            double r=random.NextDouble()*2.2+1.1;
            double x=random.NextDouble()*W, y=random.NextDouble()*H;
            var transform=new TranslateTransform(0,y);
            var flake=new Ellipse { Width=r,Height=r,Fill=Ink("#E3F8FF"),Opacity=x is >52 and <226 ? .31 : .78, RenderTransform=transform };
            SetLeft(flake,x);
            Children.Add(flake);
            double duration=17+random.NextDouble()*16;
            void Animate(DependencyProperty property,DoubleAnimation animation)
            {
                animation.RepeatBehavior=RepeatBehavior.Forever;
                Storyboard.SetTarget(animation,transform);
                Storyboard.SetTargetProperty(animation,new PropertyPath(property));
                _snow.Children.Add(animation);
            }
            Animate(TranslateTransform.YProperty,new DoubleAnimation(-5,H+5,TimeSpan.FromSeconds(duration)) {
                BeginTime=TimeSpan.FromSeconds(-duration*y/H) });
            Animate(TranslateTransform.XProperty,new DoubleAnimation(-6,6,TimeSpan.FromSeconds(4+random.NextDouble()*5)) {
                EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}, AutoReverse=true, BeginTime=TimeSpan.FromSeconds(-random.NextDouble()*8) });
        }
    }
}
