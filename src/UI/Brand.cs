using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

class BrandedForm : Form {
    // One shared multi-resolution icon for the lifetime of the UI process.
    static readonly Icon AppIcon = new Icon(typeof(BrandedForm).Assembly.GetManifestResourceStream("DiskRescue.ico"));
    public BrandedForm(){ Icon=AppIcon; }
}

sealed class Wordmark : Control {
    public static readonly Color Ink=Color.FromArgb(16,41,64), Action=Color.FromArgb(0,117,104),
        Paper=Color.FromArgb(248,251,250), Mint=Color.FromArgb(186,244,223);

    public Wordmark(){
        AccessibleName=Text="DiskRescue";
        AccessibleRole=AccessibleRole.StaticText;
        TabStop=false;
        ResizeRedraw=DoubleBuffered=true;
        BackColor=Ink;
        ForeColor=Color.White;
    }

    protected override void OnPaint(PaintEventArgs e){
        // Scale both parts together, even on a narrow transfer page.
        var g=e.Graphics;
        float unit=System.Math.Min(Width/220f,Height/64f);
        if(unit<=0)return;
        var state=g.Save();
        g.TranslateTransform(0,(Height-64*unit)/2);
        g.ScaleTransform(unit,unit);
        using(var font=new Font("Segoe UI",28,FontStyle.Bold,GraphicsUnit.Pixel))
        using(var format=new StringFormat{LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap})
            g.DrawString(Text,font,Brushes.White,new RectangleF(47,0,173,64),format);
        g.TranslateTransform(0,12);
        g.ScaleTransform(40f/64,40f/64);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        // Reverse mark in the same 64-unit coordinates as brand/reverse.svg.
        using(var path=new GraphicsPath())
        using(var mint=new SolidBrush(Mint)){
            path.AddLine(4,4,31,4);
            path.AddArc(3,4,56,56,-90,180);
            path.AddLines(new[]{new Point(4,60),new Point(4,35),new Point(15,35),new Point(15,49),new Point(31,49)});
            path.AddArc(14,15,34,34,90,-180);
            path.AddLines(new[]{new Point(15,15),new Point(15,23),new Point(19,23),new Point(10,34),new Point(0,23),new Point(4,23)});
            path.CloseFigure();
            g.FillPath(mint,path);
            g.FillEllipse(Brushes.White,23,24,16,16);
        }
        g.Restore(state);
    }
}
