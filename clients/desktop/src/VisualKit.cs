using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
namespace RemoteLink {
 internal static class Design
 {
  public static readonly Color Canvas = Color.FromArgb(244,246,250);
  public static readonly Color Surface = Color.White;
  public static readonly Color Ink = Color.FromArgb(23,31,48);
  public static readonly Color Muted = Color.FromArgb(91,103,125);
  public static readonly Color Line = Color.FromArgb(226,231,241);
  public static readonly Color Accent = Color.FromArgb(77,87,229);
  public static readonly Color AccentSoft = Color.FromArgb(235,237,255);
  public static readonly Color Green = Color.FromArgb(16,132,97);
  public static readonly Color GreenSoft = Color.FromArgb(231,247,240);
  public static readonly Color Danger = Color.FromArgb(183,43,61);

  public static int Px(Control control,int logical)
  {
   return (int)Math.Round(logical*Math.Max(96,control.DeviceDpi)/96f);
  }

  public static float Factor(Control control)
  {
   return Math.Max(96,control.DeviceDpi)/96f;
  }

  public static Font PixelFont(Control control,float points,bool bold=false,string family="Microsoft YaHei UI")
  {
   return new Font(family,points*Math.Max(96,control.DeviceDpi)/72f,
    bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
  }

  public static Font Font(float size,bool bold=false)
  {
   return new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular);
  }

  public static GraphicsPath Round(RectangleF rectangle,float radius)
  {
   var path=new GraphicsPath();
   float diameter=Math.Min(radius*2,Math.Min(rectangle.Width,rectangle.Height));
   if(diameter<=1) {
    path.AddRectangle(rectangle);
    return path;
   }
   path.AddArc(rectangle.X,rectangle.Y,diameter,diameter,180,90);
   path.AddArc(rectangle.Right-diameter,rectangle.Y,diameter,diameter,270,90);
   path.AddArc(rectangle.Right-diameter,rectangle.Bottom-diameter,diameter,diameter,0,90);
   path.AddArc(rectangle.X,rectangle.Bottom-diameter,diameter,diameter,90,90);
   path.CloseFigure();
   return path;
  }

  public static void Fill(Graphics graphics,RectangleF rectangle,float radius,Color color)
  {
   using(var path=Round(rectangle,radius))
   using(var brush=new SolidBrush(color))graphics.FillPath(brush,path);
  }

  public static void Stroke(Graphics graphics,RectangleF rectangle,float radius,Color color,float width=1)
  {
   using(var path=Round(rectangle,radius))
   using(var pen=new Pen(color,width))graphics.DrawPath(pen,path);
  }

  public static void PaintBackdrop(Control control,Graphics graphics)
  {
   var hero=control.Parent as HeroCard;
   if(hero!=null) {
    hero.PaintChildBackdrop(control,graphics);
    return;
   }
   using(var brush=new SolidBrush(BackdropColor(control.Parent)))
    graphics.FillRectangle(brush,control.ClientRectangle);
  }

  private static Color BackdropColor(Control parent)
  {
   for(Control ancestor=parent;ancestor!=null;ancestor=ancestor.Parent) {
    var card=ancestor as RoundedCard;
    if(card!=null)return card.Surface;
    if(ancestor.BackColor.A==255)return ancestor.BackColor;
   }
   return Canvas;
  }

  public static Color Mix(Color from,Color to,float ratio)
  {
   return Color.FromArgb((int)(from.R+(to.R-from.R)*ratio),
    (int)(from.G+(to.G-from.G)*ratio),(int)(from.B+(to.B-from.B)*ratio));
  }

  public static void Icon(Graphics graphics,string name,RectangleF rectangle,Color color,float weight=1.8f)
  {
   // 图标使用 24×24 逻辑坐标。异常时也恢复调用方的绘制变换，避免污染后续控件。
   var state=graphics.Save();
   try {
    graphics.TranslateTransform(rectangle.X,rectangle.Y);
    graphics.ScaleTransform(rectangle.Width/24f,rectangle.Height/24f);
    using(var pen=new Pen(color,weight)) {
     pen.StartCap=LineCap.Round;
     pen.EndCap=LineCap.Round;
     pen.LineJoin=LineJoin.Round;
     DrawIcon(graphics,pen,name);
    }
   } finally {
    graphics.Restore(state);
   }
  }

  private static void DrawIcon(Graphics graphics,Pen pen,string name)
  {
   switch(name) {
    case "link":
     graphics.DrawArc(pen,2,5,13,10,90,270);
     graphics.DrawArc(pen,9,9,13,10,270,270);
     graphics.DrawLine(pen,9,12,15,12);
     break;
    case "monitor":
     DrawMonitor(graphics,pen);
     break;
    case "devices":
     DrawDevices(graphics,pen);
     break;
    case "settings":
     DrawSettings(graphics,pen);
     break;
    case "help":
     DrawHelp(graphics,pen);
     break;
    case "copy":
     DrawCopy(graphics,pen);
     break;
    case "arrow":
     graphics.DrawLine(pen,4,12,20,12);
     graphics.DrawLines(pen,new[]{new PointF(14,6),new PointF(20,12),new PointF(14,18)});
     break;
    case "search":
     graphics.DrawEllipse(pen,3,3,12,12);
     graphics.DrawLine(pen,14,14,21,21);
     break;
    case "shield":
     DrawShield(graphics,pen);
     break;
    case "plus":
     graphics.DrawLine(pen,12,5,12,19);
     graphics.DrawLine(pen,5,12,19,12);
     break;
    case "stop":
     using(var path=Round(new RectangleF(5,5,14,14),2))graphics.DrawPath(pen,path);
     break;
    default:
     graphics.DrawEllipse(pen,5,5,14,14);
     break;
   }
  }

  private static void DrawMonitor(Graphics graphics,Pen pen)
  {
   using(var path=Round(new RectangleF(2,3,20,14),2))graphics.DrawPath(pen,path);
   graphics.DrawLine(pen,12,17,12,21);
   graphics.DrawLine(pen,7,21,17,21);
  }

  private static void DrawDevices(Graphics graphics,Pen pen)
  {
   using(var path=Round(new RectangleF(2,3,16,12),2))graphics.DrawPath(pen,path);
   graphics.DrawLine(pen,10,15,10,20);
   graphics.DrawLine(pen,6,20,13,20);
   using(var path=Round(new RectangleF(17,9,5,12),1.4f))graphics.DrawPath(pen,path);
  }

  private static void DrawSettings(Graphics graphics,Pen pen)
  {
   graphics.DrawEllipse(pen,8,8,8,8);
   graphics.DrawEllipse(pen,3,3,18,18);
   for(int index=0;index<8;index++) {
    double angle=index*Math.PI/4;
    graphics.DrawLine(pen,12+(float)Math.Cos(angle)*9,12+(float)Math.Sin(angle)*9,
     12+(float)Math.Cos(angle)*11,12+(float)Math.Sin(angle)*11);
   }
  }

  private static void DrawHelp(Graphics graphics,Pen pen)
  {
   graphics.DrawEllipse(pen,3,3,18,18);
   graphics.DrawArc(pen,8,6,8,8,180,225);
   graphics.DrawLine(pen,12,13,12,15);
   graphics.DrawLine(pen,12,18,12.1f,18);
  }

  private static void DrawCopy(Graphics graphics,Pen pen)
  {
   using(var path=Round(new RectangleF(8,7,12,14),2))graphics.DrawPath(pen,path);
   graphics.DrawLines(pen,new[]{new PointF(5,17),new PointF(4,17),new PointF(4,3),new PointF(16,3),new PointF(16,4)});
  }

  private static void DrawShield(Graphics graphics,Pen pen)
  {
   graphics.DrawPolygon(pen,new[]{new PointF(12,2),new PointF(21,6),new PointF(19,16),
    new PointF(12,22),new PointF(5,16),new PointF(3,6)});
   graphics.DrawLines(pen,new[]{new PointF(8,12),new PointF(11,15),new PointF(16,9)});
  }
 }
 internal class SoftButton : Button
 {
  public Color FillColor=Design.Surface;
  public Color TextColor=Design.Ink;
  public Color BorderColor=Design.Line;
  public int Radius=9;
  public string IconName="";
  public bool AlignLeft=false;
  public bool BorderVisible=true;
  public bool Primary=false;
  private bool hovered,pressed;

  public SoftButton()
  {
   SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer
    |ControlStyles.Opaque|ControlStyles.ResizeRedraw,true);
   SetStyle(ControlStyles.SupportsTransparentBackColor,false);
   FlatStyle=FlatStyle.Flat;
   FlatAppearance.BorderSize=0;
   BackColor=Design.Surface;
   UseVisualStyleBackColor=false;
   Cursor=Cursors.Hand;
   Font=Design.Font(10,true);
  }

  protected override void OnMouseEnter(EventArgs args)
  {
   hovered=true;
   Invalidate();
   base.OnMouseEnter(args);
  }

  protected override void OnMouseLeave(EventArgs args)
  {
   hovered=false;
   pressed=false;
   Invalidate();
   base.OnMouseLeave(args);
  }

  protected override void OnMouseDown(MouseEventArgs args)
  {
   pressed=true;
   Invalidate();
   base.OnMouseDown(args);
  }

  protected override void OnMouseUp(MouseEventArgs args)
  {
   pressed=false;
   Invalidate();
   base.OnMouseUp(args);
  }

  protected override void OnEnabledChanged(EventArgs args)
  {
   Invalidate();
   base.OnEnabledChanged(args);
  }

  protected override void OnPaintBackground(PaintEventArgs args)
  {
   Design.PaintBackdrop(this,args.Graphics);
  }

  protected override void OnGotFocus(EventArgs args)
  {
   base.OnGotFocus(args);
   Invalidate();
  }

  protected override void OnLostFocus(EventArgs args)
  {
   base.OnLostFocus(args);
   Invalidate();
  }

  protected override void OnParentChanged(EventArgs args)
  {
   base.OnParentChanged(args);
   Invalidate();
  }

  protected override void OnPaint(PaintEventArgs args)
  {
   var graphics=args.Graphics;
   // 每次绘制都初始化完整背景，包括禁用和按压状态，避免透明圆角残留。
   Design.PaintBackdrop(this,graphics);
   graphics.SmoothingMode=SmoothingMode.AntiAlias;
   DrawSurface(graphics);
   DrawFocus(graphics);
   DrawContent(graphics,Enabled?TextColor:Color.FromArgb(148,157,173));
  }

  private void DrawSurface(Graphics graphics)
  {
   int edge=Design.Px(this,1);
   var bounds=new RectangleF(edge,edge,Width-edge*2,Height-edge*2);
   Color fill=Enabled?FillColor:Design.Mix(FillColor,Design.Canvas,.57f);
   if(Enabled&&hovered)fill=Design.Mix(fill,Primary?Color.Black:Design.Accent,pressed?.12f:.065f);
   Design.Fill(graphics,bounds,Design.Px(this,Radius),fill);
   if(BorderVisible)Design.Stroke(graphics,bounds,Design.Px(this,Radius),Enabled?BorderColor:Design.Line);
  }

  private void DrawFocus(Graphics graphics)
  {
   if(!Focused||!ShowFocusCues)return;
   var bounds=new RectangleF(Design.Px(this,3),Design.Px(this,3),
    Width-Design.Px(this,6),Height-Design.Px(this,6));
   Design.Stroke(graphics,bounds,Design.Px(this,Radius-2),Design.Accent,1.5f);
  }

  private void DrawContent(Graphics graphics,Color textColor)
  {
   var textSize=TextRenderer.MeasureText(graphics,Text,Font,Size.Empty,
    TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
   int iconSize=String.IsNullOrEmpty(IconName)?0:Design.Px(this,18);
   int gap=iconSize>0?Design.Px(this,8):0;
   int x=AlignLeft?Design.Px(this,14):Math.Max(Design.Px(this,8),(Width-textSize.Width-iconSize-gap)/2);
   int y=(Height-iconSize)/2;
   if(iconSize>0) {
    Design.Icon(graphics,IconName,new RectangleF(x,y,iconSize,iconSize),textColor);
    x+=iconSize+gap;
   }
   var textBounds=new Rectangle(x,0,Math.Max(0,Width-x-Design.Px(this,7)),Height);
   TextRenderer.DrawText(graphics,Text,Font,textBounds,textColor,
    TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.SingleLine
    |TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);
  }
 }

 internal class RoundedCard : Panel
 {
  public Color Surface=Design.Surface;
  public int Radius=16;
  public Color Outline=Design.Line;
  public bool ShowOutline=true;

  public RoundedCard()
  {
   SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint
    |ControlStyles.ResizeRedraw|ControlStyles.SupportsTransparentBackColor,true);
   BackColor=Color.Transparent;
  }

  protected override void OnPaintBackground(PaintEventArgs args)
  {
   var graphics=args.Graphics;
   Design.PaintBackdrop(this,graphics);
   if(Width<4||Height<4)return;
   graphics.SmoothingMode=SmoothingMode.AntiAlias;
   int edge=Design.Px(this,3);
   int inset=Design.Px(this,7);
   int radius=Design.Px(this,Radius);
   var bounds=new RectangleF(edge,edge,Width-inset,Height-inset);
   Design.Fill(graphics,new RectangleF(edge,Design.Px(this,6),Width-inset,Height-inset),
    radius,Color.FromArgb(19,68,82,119));
   Design.Fill(graphics,bounds,radius,Surface);
   if(ShowOutline)Design.Stroke(graphics,bounds,radius,Outline);
  }
 }

 internal sealed class HeroCard : RoundedCard
 {
  public HeroCard()
  {
   ShowOutline=false;
  }

  protected override void OnPaintBackground(PaintEventArgs args)
  {
   PaintSurface(args.Graphics);
  }

  internal void PaintChildBackdrop(Control child,Graphics graphics)
  {
   var state=graphics.Save();
   try {
    graphics.SetClip(child.ClientRectangle,CombineMode.Intersect);
    graphics.TranslateTransform(-child.Left,-child.Top);
    PaintSurface(graphics);
   } finally {
    graphics.Restore(state);
   }
  }

  private void PaintSurface(Graphics graphics)
  {
   // 子控件背景使用同一父级逻辑坐标系，从而保持渐变与阴影连续。
   var backdropColor=Parent!=null&&Parent.BackColor.A==255?Parent.BackColor:Design.Canvas;
   using(var backdrop=new SolidBrush(backdropColor))graphics.FillRectangle(backdrop,ClientRectangle);
   graphics.SmoothingMode=SmoothingMode.AntiAlias;
   if(Width<4||Height<4)return;

   float factor=Design.Factor(this);
   float logicalWidth=Width/factor,logicalHeight=Height/factor;
   var state=graphics.Save();
   try {
    graphics.ScaleTransform(factor,factor);
    DrawHeroGradient(graphics,logicalWidth,logicalHeight);
   } finally {
    graphics.Restore(state);
   }
  }

  private static void DrawHeroGradient(Graphics graphics,float width,float height)
  {
   var rectangle=new RectangleF(3,3,width-7,height-7);
   using(var path=Design.Round(rectangle,20))
   using(var gradient=new LinearGradientBrush(rectangle,Color.FromArgb(30,39,86),Color.FromArgb(69,77,169),30f)) {
    graphics.FillPath(gradient,path);
    graphics.SetClip(path,CombineMode.Intersect);
    DrawOrbitDecoration(graphics,width,height);
    if(width>470)DrawDeviceDecoration(graphics,width);
   }
  }

  private static void DrawOrbitDecoration(Graphics graphics,float width,float height)
  {
   float centerX=width-40,centerY=height/2f+11;
   using(var pen=new Pen(Color.FromArgb(35,220,235,255),1)) {
    for(int index=0;index<4;index++)
     graphics.DrawEllipse(pen,centerX-48-index*27,centerY-48-index*27,96+index*54,96+index*54);
   }
  }

  private static void DrawDeviceDecoration(Graphics graphics,float width)
  {
   using(var line=new Pen(Color.FromArgb(125,180,198,255),1.4f)) {
    line.DashStyle=DashStyle.Dash;
    graphics.DrawLine(line,width-184,95,width-92,145);
   }
   var monitor=new RectangleF(width-160,45,117,78);
   Design.Fill(graphics,monitor,10,Color.FromArgb(64,201,217,255));
   Design.Stroke(graphics,monitor,10,Color.FromArgb(165,205,220,255),1.5f);
   Design.Icon(graphics,"monitor",new RectangleF(width-121,63,40,40),Color.White,1.4f);
   var devices=new RectangleF(width-108,130,70,55);
   Design.Fill(graphics,devices,9,Color.FromArgb(68,34,51,112));
   Design.Stroke(graphics,devices,9,Color.FromArgb(150,192,209,255),1.4f);
   Design.Icon(graphics,"devices",new RectangleF(width-88,144,29,29),Color.White,1.5f);
  }
 }
 internal sealed class IconTile : Control
 {
  private readonly string kind;
  private readonly Color fill,stroke;

  public IconTile(string name,Color back,Color fore)
  {
   kind=name;
   fill=back;
   stroke=fore;
   SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.SupportsTransparentBackColor,true);
   BackColor=Color.Transparent;
   TabStop=false;
  }

  protected override void OnPaint(PaintEventArgs args)
  {
   var graphics=args.Graphics;
   Design.PaintBackdrop(this,graphics);
   graphics.SmoothingMode=SmoothingMode.AntiAlias;
   Design.Fill(graphics,new RectangleF(1,1,Width-2,Height-2),Design.Px(this,12),fill);
   float side=Math.Min(Width,Height)*.48f;
   Design.Icon(graphics,kind,new RectangleF((Width-side)/2,(Height-side)/2,side,side),stroke);
  }
 }

 internal sealed class DotChip : Label
 {
  public Color Chip=Design.GreenSoft;
  public Color Dot=Design.Green;

  public DotChip()
  {
   SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);
   BackColor=Color.Transparent;
   Font=Design.Font(9,true);
   AutoSize=false;
   ForeColor=Design.Green;
   TextAlign=ContentAlignment.MiddleLeft;
  }

  protected override void OnPaint(PaintEventArgs args)
  {
   var graphics=args.Graphics;
   Design.PaintBackdrop(this,graphics);
   graphics.SmoothingMode=SmoothingMode.AntiAlias;
   Design.Fill(graphics,new RectangleF(1,1,Width-2,Height-2),Height/2,Chip);
   int size=Design.Px(this,7);
   using(var brush=new SolidBrush(Dot))
    graphics.FillEllipse(brush,Design.Px(this,11),(Height-size)/2,size,size);
   var bounds=new Rectangle(Design.Px(this,23),0,Width-Design.Px(this,29),Height);
   TextRenderer.DrawText(graphics,Text,Font,bounds,ForeColor,
    TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);
  }
 }

 internal sealed class DeviceList : ListView
 {
  private readonly ImageList spacers=new ImageList();
  private Bitmap spacerBitmap;

  public DeviceList()
  {
   ConfigureList();
   InitializeSpacer();
   DrawColumnHeader+=(sender,args)=>PaintColumnHeader(args);
   DrawItem+=(sender,args)=>{if(View!=View.Details)args.DrawDefault=true;};
   DrawSubItem+=(sender,args)=>PaintSubItem(args);
  }

  private void ConfigureList()
  {
   SetStyle(ControlStyles.OptimizedDoubleBuffer,true);
   DoubleBuffered=true;
   OwnerDraw=true;
   View=View.Details;
   FullRowSelect=true;
   HideSelection=false;
   MultiSelect=false;
   BorderStyle=BorderStyle.None;
   BackColor=Color.White;
   ForeColor=Design.Ink;
   Font=Design.Font(9.5f);
   HeaderStyle=ColumnHeaderStyle.Nonclickable;
  }

  private void InitializeSpacer()
  {
   spacers.ImageSize=new Size(1,40);
   spacerBitmap=new Bitmap(1,40);
   spacers.Images.Add(spacerBitmap);
   SmallImageList=spacers;
   HandleCreated+=(sender,args)=>UpdateSpacer();
   DpiChangedAfterParent+=(sender,args)=>UpdateSpacer();
  }

  private void PaintColumnHeader(DrawListViewColumnHeaderEventArgs args)
  {
   args.Graphics.FillRectangle(Brushes.White,args.Bounds);
   int inset=Design.Px(this,12);
   var bounds=new Rectangle(args.Bounds.X+inset,args.Bounds.Y,args.Bounds.Width-inset,args.Bounds.Height);
   using(var font=Design.PixelFont(this,9,true))
    TextRenderer.DrawText(args.Graphics,args.Header.Text,font,bounds,Design.Muted,
     TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.EndEllipsis);
   DrawRowDivider(args.Graphics,args.Bounds);
  }

  private void PaintSubItem(DrawListViewSubItemEventArgs args)
  {
   var graphics=args.Graphics;
   graphics.SmoothingMode=SmoothingMode.AntiAlias;
   using(var brush=new SolidBrush(args.Item.Selected?Design.AccentSoft:Color.White))
    graphics.FillRectangle(brush,args.Bounds);
   if(args.ColumnIndex==0)PaintDeviceName(args);
   else if(args.ColumnIndex==1)PaintOnlineStatus(args);
   else PaintCapability(args);
   DrawRowDivider(graphics,args.Bounds);
  }

  private void PaintDeviceName(DrawListViewSubItemEventArgs args)
  {
   var graphics=args.Graphics;
   var bounds=args.Bounds;
   Func<int,int> scale=value=>Design.Px(this,value);
   Design.Fill(graphics,new RectangleF(bounds.X+scale(8),bounds.Y+scale(7),scale(28),scale(28)),
    scale(7),args.Item.Selected?Color.White:Design.Canvas);
   Design.Icon(graphics,"monitor",new RectangleF(bounds.X+scale(14),bounds.Y+scale(13),scale(16),scale(16)),Design.Accent);
   var textBounds=new Rectangle(bounds.X+scale(44),bounds.Y,Math.Max(0,bounds.Width-scale(48)),bounds.Height);
   using(var font=Design.PixelFont(this,9.5f,true))
    TextRenderer.DrawText(graphics,args.SubItem.Text,font,textBounds,Design.Ink,
     TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
  }

  private void PaintOnlineStatus(DrawListViewSubItemEventArgs args)
  {
   var graphics=args.Graphics;
   var bounds=args.Bounds;
   Func<int,int> scale=value=>Design.Px(this,value);
   var badge=new RectangleF(bounds.X+scale(9),bounds.Y+(bounds.Height-scale(24))/2,
    Math.Min(scale(71),bounds.Width-scale(13)),scale(24));
   Design.Fill(graphics,badge,scale(12),Design.GreenSoft);
   using(var brush=new SolidBrush(Design.Green))
    graphics.FillEllipse(brush,badge.X+scale(9),badge.Y+scale(9),scale(6),scale(6));
   var textBounds=new Rectangle((int)badge.X+scale(19),(int)badge.Y,(int)badge.Width-scale(20),(int)badge.Height);
   using(var font=Design.PixelFont(this,8.5f,true))
    TextRenderer.DrawText(graphics,args.SubItem.Text,font,textBounds,Design.Green,
     TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding);
  }

  private void PaintCapability(DrawListViewSubItemEventArgs args)
  {
   var bounds=args.Bounds;
   int inset=Design.Px(this,12);
   var textBounds=new Rectangle(bounds.X+inset,bounds.Y,Math.Max(0,bounds.Width-inset),bounds.Height);
   using(var font=Design.PixelFont(this,9))
    TextRenderer.DrawText(args.Graphics,args.SubItem.Text,font,textBounds,Design.Muted,
     TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
  }

  private static void DrawRowDivider(Graphics graphics,Rectangle bounds)
  {
   using(var pen=new Pen(Design.Line))
    graphics.DrawLine(pen,bounds.Left,bounds.Bottom-1,bounds.Right,bounds.Bottom-1);
  }

  private void UpdateSpacer()
  {
   int height=Design.Px(this,40);
   if(spacers.ImageSize.Height==height)return;
   SmallImageList=null;
   spacers.Images.Clear();
   if(spacerBitmap!=null)spacerBitmap.Dispose();
   spacers.ImageSize=new Size(1,height);
   spacerBitmap=new Bitmap(1,height);
   spacers.Images.Add(spacerBitmap);
   SmallImageList=spacers;
   Invalidate();
  }

  protected override void Dispose(bool disposing)
  {
   if(disposing) {
    spacers.Dispose();
    if(spacerBitmap!=null) {
     spacerBitmap.Dispose();
     spacerBitmap=null;
    }
   }
   base.Dispose(disposing);
  }
 }

 internal sealed class StepStrip : Control
 {
  private int stage;
  public int Stage
  {
   get{return stage;}
   set{stage=value;Invalidate();}
  }

  public StepStrip()
  {
   SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer
    |ControlStyles.SupportsTransparentBackColor|ControlStyles.ResizeRedraw,true);
   BackColor=Color.Transparent;
   TabStop=false;
   AccessibleName="Session progress";
  }

  protected override void OnPaint(PaintEventArgs args)
  {
   var graphics=args.Graphics;
   Design.PaintBackdrop(this,graphics);
   graphics.SmoothingMode=SmoothingMode.AntiAlias;
   string[] labels={"输入设备码","对方确认","开始观看"};
   float unit=Width/3f,centerY=Design.Px(this,16);
   using(var pen=new Pen(Design.Line,2))
    graphics.DrawLine(pen,unit/2,centerY,Width-unit/2,centerY);
   for(int index=0;index<labels.Length;index++)
    DrawStep(graphics,index,labels[index],unit,centerY);
  }

  private void DrawStep(Graphics graphics,int index,string label,float unit,float centerY)
  {
   Func<int,int> scale=value=>Design.Px(this,value);
   float center=unit*(index+.5f);
   Color dot=index<=stage?Design.Accent:Color.FromArgb(194,202,218);
   Design.Fill(graphics,new RectangleF(center-scale(12),centerY-scale(12),scale(24),scale(24)),
    scale(12),index==stage?Design.AccentSoft:Design.Canvas);
   using(var brush=new SolidBrush(dot))
    graphics.FillEllipse(brush,center-scale(5),centerY-scale(5),scale(10),scale(10));
   var bounds=new Rectangle((int)(unit*index),scale(31),(int)unit,scale(24));
   using(var font=Design.PixelFont(this,8.5f,index==stage))
    TextRenderer.DrawText(graphics,label,font,bounds,index==stage?Design.Accent:Design.Muted,
     TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
  }
 }
}
