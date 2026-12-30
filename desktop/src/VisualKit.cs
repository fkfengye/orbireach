using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
namespace RemoteLink {
 internal static class Design {
  public static readonly Color Canvas=Color.FromArgb(244,246,250),Surface=Color.White,Ink=Color.FromArgb(23,31,48),Muted=Color.FromArgb(91,103,125),Line=Color.FromArgb(226,231,241),Accent=Color.FromArgb(77,87,229),AccentSoft=Color.FromArgb(235,237,255),Green=Color.FromArgb(16,132,97),GreenSoft=Color.FromArgb(231,247,240),Danger=Color.FromArgb(183,43,61);
  public static int Px(Control c,int logical){return (int)Math.Round(logical*Math.Max(96,c.DeviceDpi)/96f);}
  public static float Factor(Control c){return Math.Max(96,c.DeviceDpi)/96f;}
  public static Font PixelFont(Control c,float points,bool bold=false,string family="Microsoft YaHei UI"){return new Font(family,points*Math.Max(96,c.DeviceDpi)/72f,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);}
  public static Font Font(float size,bool bold=false){return new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular);}
  public static GraphicsPath Round(RectangleF r,float radius){
   var p=new GraphicsPath();float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));if(d<=1){p.AddRectangle(r);return p;}
   p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);
   p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
  }
  public static void Fill(Graphics g,RectangleF r,float rad,Color c){using(var p=Round(r,rad))using(var b=new SolidBrush(c))g.FillPath(b,p);}
  public static void Stroke(Graphics g,RectangleF r,float rad,Color c,float width=1){using(var p=Round(r,rad))using(var pen=new Pen(c,width))g.DrawPath(pen,p);}
  public static void PaintBackdrop(Control control,Graphics g){
   var parent=control.Parent;
   if(parent is HeroCard){
    ((HeroCard)parent).PaintChildBackdrop(control,g);return;
   }
   Color color=Canvas;
   for(Control c=parent;c!=null;c=c.Parent){
    var card=c as RoundedCard;
    if(card!=null){color=card.Surface;break;}
    if(c.BackColor.A==255){color=c.BackColor;break;}
   }
   using(var brush=new SolidBrush(color))g.FillRectangle(brush,control.ClientRectangle);
  }
  public static Color Mix(Color a,Color b,float t){return Color.FromArgb((int)(a.R+(b.R-a.R)*t),(int)(a.G+(b.G-a.G)*t),(int)(a.B+(b.B-a.B)*t));}
  public static void Icon(Graphics g,string name,RectangleF r,Color color,float weight=1.8f){
   var old=g.Transform;g.TranslateTransform(r.X,r.Y);g.ScaleTransform(r.Width/24f,r.Height/24f);
   using(var p=new Pen(color,weight)){p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
    switch(name){
     case "link":g.DrawArc(p,2,5,13,10,90,270);g.DrawArc(p,9,9,13,10,270,270);g.DrawLine(p,9,12,15,12);break;
     case "monitor":using(var path=Round(new RectangleF(2,3,20,14),2))g.DrawPath(p,path);g.DrawLine(p,12,17,12,21);g.DrawLine(p,7,21,17,21);break;
     case "devices":using(var path=Round(new RectangleF(2,3,16,12),2))g.DrawPath(p,path);g.DrawLine(p,10,15,10,20);g.DrawLine(p,6,20,13,20);using(var path=Round(new RectangleF(17,9,5,12),1.4f))g.DrawPath(p,path);break;
     case "settings":g.DrawEllipse(p,8,8,8,8);g.DrawEllipse(p,3,3,18,18);for(int i=0;i<8;i++){double a=i*Math.PI/4;g.DrawLine(p,12+(float)Math.Cos(a)*9,12+(float)Math.Sin(a)*9,12+(float)Math.Cos(a)*11,12+(float)Math.Sin(a)*11);}break;
     case "help":g.DrawEllipse(p,3,3,18,18);g.DrawArc(p,8,6,8,8,180,225);g.DrawLine(p,12,13,12,15);g.DrawLine(p,12,18,12.1f,18);break;
     case "copy":using(var path=Round(new RectangleF(8,7,12,14),2))g.DrawPath(p,path);g.DrawLines(p,new[]{new PointF(5,17),new PointF(4,17),new PointF(4,3),new PointF(16,3),new PointF(16,4)});break;
     case "arrow":g.DrawLine(p,4,12,20,12);g.DrawLines(p,new[]{new PointF(14,6),new PointF(20,12),new PointF(14,18)});break;
     case "search":g.DrawEllipse(p,3,3,12,12);g.DrawLine(p,14,14,21,21);break;
     case "shield":g.DrawPolygon(p,new[]{new PointF(12,2),new PointF(21,6),new PointF(19,16),new PointF(12,22),new PointF(5,16),new PointF(3,6)});g.DrawLines(p,new[]{new PointF(8,12),new PointF(11,15),new PointF(16,9)});break;
     case "plus":g.DrawLine(p,12,5,12,19);g.DrawLine(p,5,12,19,12);break;
     case "stop":using(var path=Round(new RectangleF(5,5,14,14),2))g.DrawPath(p,path);break;
     default:g.DrawEllipse(p,5,5,14,14);break;
    }
   }g.Transform=old;old.Dispose();
  }
 }
 internal class SoftButton:Button {
  public Color FillColor=Design.Surface,TextColor=Design.Ink,BorderColor=Design.Line;
  public int Radius=9; public string IconName="";public bool AlignLeft=false;public bool BorderVisible=true;public bool Primary=false;
  bool hovered,pressed;
  public SoftButton(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque|ControlStyles.ResizeRedraw,true);SetStyle(ControlStyles.SupportsTransparentBackColor,false);FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;BackColor=Design.Surface;UseVisualStyleBackColor=false;Cursor=Cursors.Hand;Font=Design.Font(10,true);}
  protected override void OnMouseEnter(EventArgs e){hovered=true;Invalidate();base.OnMouseEnter(e);}
  protected override void OnMouseLeave(EventArgs e){hovered=false;pressed=false;Invalidate();base.OnMouseLeave(e);}
  protected override void OnMouseDown(MouseEventArgs e){pressed=true;Invalidate();base.OnMouseDown(e);}
  protected override void OnMouseUp(MouseEventArgs e){pressed=false;Invalidate();base.OnMouseUp(e);}
  protected override void OnEnabledChanged(EventArgs e){Invalidate();base.OnEnabledChanged(e);}
  protected override void OnPaintBackground(PaintEventArgs e){Design.PaintBackdrop(this,e.Graphics);}
  protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
  protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
  protected override void OnParentChanged(EventArgs e){base.OnParentChanged(e);Invalidate();}
  protected override void OnPaint(PaintEventArgs e){
   var g=e.Graphics;
   // Explicitly initialize the entire client rectangle on EVERY paint, including disabled/focused/pressed states.
   Design.PaintBackdrop(this,g);
   g.SmoothingMode=SmoothingMode.AntiAlias;int edge=Design.Px(this,1);var r=new RectangleF(edge,edge,Width-edge*2,Height-edge*2);
   Color fill=Enabled?FillColor:Design.Mix(FillColor,Design.Canvas,.57f),tc=Enabled?TextColor:Color.FromArgb(148,157,173);
   if(Enabled&&hovered)fill=Design.Mix(fill,Primary?Color.Black:Design.Accent,pressed?.12f:.065f);
   Design.Fill(g,r,Design.Px(this,Radius),fill);if(BorderVisible)Design.Stroke(g,r,Design.Px(this,Radius),Enabled?BorderColor:Design.Line);
   if(Focused&&ShowFocusCues)Design.Stroke(g,new RectangleF(Design.Px(this,3),Design.Px(this,3),Width-Design.Px(this,6),Height-Design.Px(this,6)),Design.Px(this,Radius-2),Design.Accent,1.5f);
   var sz=TextRenderer.MeasureText(g,Text,Font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
   int icon=String.IsNullOrEmpty(IconName)?0:Design.Px(this,18), gap=icon>0?Design.Px(this,8):0;
   int x=AlignLeft?Design.Px(this,14):Math.Max(Design.Px(this,8),(Width-sz.Width-icon-gap)/2);int y=(Height-icon)/2;
   if(icon>0){Design.Icon(g,IconName,new RectangleF(x,y,icon,icon),tc);x+=icon+gap;}
   TextRenderer.DrawText(g,Text,Font,new Rectangle(x,0,Math.Max(0,Width-x-Design.Px(this,7)),Height),tc,TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);
  }
 }
 internal class RoundedCard:Panel {
  public Color Surface=Design.Surface; public int Radius=16; public Color Outline=Design.Line;public bool ShowOutline=true;
  public RoundedCard(){SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw|ControlStyles.SupportsTransparentBackColor,true);BackColor=Color.Transparent;}
  protected override void OnPaintBackground(PaintEventArgs e){Design.PaintBackdrop(this,e.Graphics);if(Width<4||Height<4)return;e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;int edge=Design.Px(this,3),inset=Design.Px(this,7),radius=Design.Px(this,Radius);var r=new RectangleF(edge,edge,Width-inset,Height-inset);Design.Fill(e.Graphics,new RectangleF(edge,Design.Px(this,6),Width-inset,Height-inset),radius,Color.FromArgb(19,68,82,119));Design.Fill(e.Graphics,r,radius,Surface);if(ShowOutline)Design.Stroke(e.Graphics,r,radius,Outline);}
 }
 internal sealed class HeroCard:RoundedCard {
  public HeroCard(){ShowOutline=false;}
  protected override void OnPaintBackground(PaintEventArgs e){PaintSurface(e.Graphics);}
  internal void PaintChildBackdrop(Control child,Graphics g){
   var state=g.Save();
   try{
    g.SetClip(child.ClientRectangle,CombineMode.Intersect);
    g.TranslateTransform(-child.Left,-child.Top);
    PaintSurface(g);
   }finally{g.Restore(state);}
  }
  void PaintSurface(Graphics g){
   // Same vector background is rendered into the child buffer in the parent's coordinate space.
   using(var backdrop=new SolidBrush(Parent!=null&&Parent.BackColor.A==255?Parent.BackColor:Design.Canvas))g.FillRectangle(backdrop,ClientRectangle);
   g.SmoothingMode=SmoothingMode.AntiAlias;
   if(Width<4||Height<4)return;float factor=Design.Factor(this);float w=Width/factor, h=Height/factor; var transform=g.Transform; g.ScaleTransform(factor,factor);
   var rect=new RectangleF(3,3,w-7,h-7);using(var p=Design.Round(rect,20))using(var grad=new LinearGradientBrush(rect,Color.FromArgb(30,39,86),Color.FromArgb(69,77,169),30f)){g.FillPath(grad,p);var clip=g.Clip;g.SetClip(p,CombineMode.Intersect);
    float cx=w-40,cy=h/2f+11;
    using(var pen=new Pen(Color.FromArgb(35,220,235,255),1)){for(int i=0;i<4;i++)g.DrawEllipse(pen,cx-48-i*27,cy-48-i*27,96+i*54,96+i*54);}
    if(w>470){using(var line=new Pen(Color.FromArgb(125,180,198,255),1.4f)){line.DashStyle=DashStyle.Dash;g.DrawLine(line,w-184,95,w-92,145);}
     Design.Fill(g,new RectangleF(w-160,45,117,78),10,Color.FromArgb(64,201,217,255));Design.Stroke(g,new RectangleF(w-160,45,117,78),10,Color.FromArgb(165,205,220,255),1.5f);Design.Icon(g,"monitor",new RectangleF(w-121,63,40,40),Color.White,1.4f);
     Design.Fill(g,new RectangleF(w-108,130,70,55),9,Color.FromArgb(68,34,51,112));Design.Stroke(g,new RectangleF(w-108,130,70,55),9,Color.FromArgb(150,192,209,255),1.4f);Design.Icon(g,"devices",new RectangleF(w-88,144,29,29),Color.White,1.5f);}
    g.Clip=clip;clip.Dispose();}g.Transform=transform;transform.Dispose();
  }
 }
 internal sealed class IconTile:Control {
  readonly string kind;readonly Color fill,stroke;
  public IconTile(string name,Color back,Color fore){kind=name;fill=back;stroke=fore;SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.SupportsTransparentBackColor,true);BackColor=Color.Transparent;TabStop=false;}
  protected override void OnPaint(PaintEventArgs e){var g=e.Graphics;Design.PaintBackdrop(this,g);g.SmoothingMode=SmoothingMode.AntiAlias;Design.Fill(g,new RectangleF(1,1,Width-2,Height-2),Design.Px(this,12),fill);float side=Math.Min(Width,Height)*.48f;Design.Icon(g,kind,new RectangleF((Width-side)/2,(Height-side)/2,side,side),stroke);}
 }
 internal sealed class DotChip:Label {
  public Color Chip=Design.GreenSoft,Dot=Design.Green;
  public DotChip(){SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);BackColor=Color.Transparent;Font=Design.Font(9,true);AutoSize=false;ForeColor=Design.Green;TextAlign=ContentAlignment.MiddleLeft;}
  protected override void OnPaint(PaintEventArgs e){var g=e.Graphics;Design.PaintBackdrop(this,g);g.SmoothingMode=SmoothingMode.AntiAlias;Design.Fill(g,new RectangleF(1,1,Width-2,Height-2),Height/2,Chip);int size=Design.Px(this,7);using(var b=new SolidBrush(Dot))g.FillEllipse(b,Design.Px(this,11),(Height-size)/2,size,size);TextRenderer.DrawText(g,Text,Font,new Rectangle(Design.Px(this,23),0,Width-Design.Px(this,29),Height),ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);}
 }
 internal sealed class DeviceList:ListView {
  readonly ImageList spacers=new ImageList(); Bitmap spacerBitmap;
  public DeviceList(){SetStyle(ControlStyles.OptimizedDoubleBuffer,true);DoubleBuffered=true;OwnerDraw=true;View=View.Details;FullRowSelect=true;HideSelection=false;MultiSelect=false;BorderStyle=BorderStyle.None;BackColor=Color.White;ForeColor=Design.Ink;Font=Design.Font(9.5f);HeaderStyle=ColumnHeaderStyle.Nonclickable;
   spacers.ImageSize=new Size(1,40);spacerBitmap=new Bitmap(1,40);spacers.Images.Add(spacerBitmap);SmallImageList=spacers;HandleCreated+=(s,e)=>UpdateSpacer();DpiChangedAfterParent+=(s,e)=>UpdateSpacer();
   DrawColumnHeader+=(s,e)=>{e.Graphics.FillRectangle(Brushes.White,e.Bounds);using(var font=Design.PixelFont(this,9,true))TextRenderer.DrawText(e.Graphics,e.Header.Text,font,new Rectangle(e.Bounds.X+Design.Px(this,12),e.Bounds.Y,e.Bounds.Width-Design.Px(this,12),e.Bounds.Height),Design.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.EndEllipsis);using(var pen=new Pen(Design.Line))e.Graphics.DrawLine(pen,e.Bounds.Left,e.Bounds.Bottom-1,e.Bounds.Right,e.Bounds.Bottom-1);};
   DrawItem+=(s,e)=>{if(View!=View.Details)e.DrawDefault=true;};
   DrawSubItem+=(s,e)=>{var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;var b=e.Bounds;Func<int,int> d=n=>Design.Px(this,n);using(var brush=new SolidBrush(e.Item.Selected?Design.AccentSoft:Color.White))g.FillRectangle(brush,b);
    if(e.ColumnIndex==0){Design.Fill(g,new RectangleF(b.X+d(8),b.Y+d(7),d(28),d(28)),d(7),e.Item.Selected?Color.White:Design.Canvas);Design.Icon(g,"monitor",new RectangleF(b.X+d(14),b.Y+d(13),d(16),d(16)),Design.Accent);using(var font=Design.PixelFont(this,9.5f,true))TextRenderer.DrawText(g,e.SubItem.Text,font,new Rectangle(b.X+d(44),b.Y,Math.Max(0,b.Width-d(48)),b.Height),Design.Ink,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);}
    else if(e.ColumnIndex==1){var r=new RectangleF(b.X+d(9),b.Y+(b.Height-d(24))/2,Math.Min(d(71),b.Width-d(13)),d(24));Design.Fill(g,r,d(12),Design.GreenSoft);using(var brush=new SolidBrush(Design.Green))g.FillEllipse(brush,r.X+d(9),r.Y+d(9),d(6),d(6));using(var font=Design.PixelFont(this,8.5f,true))TextRenderer.DrawText(g,e.SubItem.Text,font,new Rectangle((int)r.X+d(19),(int)r.Y,(int)r.Width-d(20),(int)r.Height),Design.Green,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding);}
    else using(var font=Design.PixelFont(this,9))TextRenderer.DrawText(g,e.SubItem.Text,font,new Rectangle(b.X+d(12),b.Y,Math.Max(0,b.Width-d(12)),b.Height),Design.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
    using(var pen=new Pen(Design.Line))g.DrawLine(pen,b.Left,b.Bottom-1,b.Right,b.Bottom-1);
   };
  }
  void UpdateSpacer(){int height=Design.Px(this,40);if(spacers.ImageSize.Height==height)return;SmallImageList=null;spacers.Images.Clear();if(spacerBitmap!=null)spacerBitmap.Dispose();spacers.ImageSize=new Size(1,height);spacerBitmap=new Bitmap(1,height);spacers.Images.Add(spacerBitmap);SmallImageList=spacers;Invalidate();}
  protected override void Dispose(bool disposing){if(disposing){spacers.Dispose();if(spacerBitmap!=null){spacerBitmap.Dispose();spacerBitmap=null;}}base.Dispose(disposing);}
 }
 internal sealed class StepStrip:Control {
  int stage;public int Stage{get{return stage;}set{stage=value;Invalidate();}}
  public StepStrip(){SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor|ControlStyles.ResizeRedraw,true);BackColor=Color.Transparent;TabStop=false;AccessibleName="Session progress";}
  protected override void OnPaint(PaintEventArgs e){
   var g=e.Graphics;Design.PaintBackdrop(this,g);g.SmoothingMode=SmoothingMode.AntiAlias;string[] labels={"输入设备码","对方确认","开始观看"};Func<int,int> d=n=>Design.Px(this,n);float unit=Width/3f,cy=d(16);
   using(var p=new Pen(Design.Line,2))g.DrawLine(p,unit/2,cy,Width-unit/2,cy);
   for(int i=0;i<3;i++){var center=unit*(i+.5f);var c=i<=stage?Design.Accent:Color.FromArgb(194,202,218);Design.Fill(g,new RectangleF(center-d(12),cy-d(12),d(24),d(24)),d(12),i==stage?Design.AccentSoft:Design.Canvas);using(var b=new SolidBrush(c))g.FillEllipse(b,center-d(5),cy-d(5),d(10),d(10));
    using(var font=Design.PixelFont(this,8.5f,i==stage))TextRenderer.DrawText(g,labels[i],font,new Rectangle((int)(unit*i),d(31),(int)unit,d(24)),i==stage?Design.Accent:Design.Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);}
  }
 }
}
