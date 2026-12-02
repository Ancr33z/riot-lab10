Add-Type -AssemblyName System.Drawing
$bitmap=[Drawing.Bitmap]::new(1500,900)
$g=[Drawing.Graphics]::FromImage($bitmap)
$g.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([Drawing.Color]::White)
$title=[Drawing.Font]::new('Arial',26,[Drawing.FontStyle]::Bold)
$font=[Drawing.Font]::new('Arial',18)
$small=[Drawing.Font]::new('Arial',15)
$pen=[Drawing.Pen]::new([Drawing.Color]::FromArgb(50,65,90),3)
$pen.CustomEndCap=[Drawing.Drawing2D.AdjustableArrowCap]::new(5,6)
function Label($text,$x,$y) { $g.DrawString($text,$small,[Drawing.Brushes]::Black,$x,$y) }
function Box($x,$y,$w,$h,$heading,$details,$color) {
    $brush=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($color))
    $g.FillRectangle($brush,$x,$y,$w,$h)
    $g.DrawRectangle([Drawing.Pens]::SlateGray,$x,$y,$w,$h)
    $g.DrawString($heading,$font,[Drawing.Brushes]::Black,$x+16,$y+16)
    $g.DrawString($details,$small,[Drawing.Brushes]::Black,[Drawing.RectangleF]::new($x+16,$y+58,$w-32,$h-64))
    $brush.Dispose()
}
$g.DrawString('Lab 10 - CI/CD - Car service (variant 5)',$title,[Drawing.Brushes]::Black,40,25)
Box 40 130 260 180 'Git repository' "main branch`nLocal commit / push`nRead by Jenkins" '#E8F0FE'
Box 360 100 720 240 'Jenkins: riot-lab10' "Checkout -> Restore -> Build -> Test -> Package -> Deploy`n`nTest: 51 unit/regression + TCP integration + load`nFailure stops the following stages; reports are archived" '#E8F5E9'
Box 1130 130 330 180 'Docker image' "riot-lab10-server:N`nN = Jenkins build number`nDocker Desktop image store" '#FFF3E0'
$g.DrawLine($pen,300,215,355,215)
$g.DrawLine($pen,1080,215,1125,215)
Box 720 450 740 320 'Kubernetes: namespace lab10' "Deployment: riot-server (1 replica), APP_VERSION=image tag`nConfigMap: APP_MODE=cicd" '#F1F4FA'
Box 770 580 250 120 'Service' "riot-server:5009`nClusterIP" '#E3F2FD'
Box 1100 580 310 120 'Pod / Server' "SQLite in emptyDir`nLogic / PubSub / voting" '#E8F5E9'
Box 40 580 250 120 'Console client' 'Runs on this computer' '#E8F0FE'
Box 340 580 310 120 'kubectl port-forward' 'localhost:5011 -> 5009' '#FFF3E0'
$g.DrawLine($pen,290,640,335,640)
$g.DrawLine($pen,650,640,765,640)
$g.DrawLine($pen,1020,640,1095,640)
$g.DrawLine($pen,900,340,900,445)
Label 'Deploy + rollout + Service smoke check' 470 370
$g.DrawLine($pen,1280,310,1280,445)
Label 'Local image' 1295 365
Label 'TCP requests / JSON responses' 60 735
Label 'CI smoke: temporary port 5012, four operations, final status Completed' 60 805
Label 'Pod replacement removes its emptyDir data. Lab9 resources are separate.' 60 840
$bitmap.Save((Join-Path $PSScriptRoot 'architecture.png'),[Drawing.Imaging.ImageFormat]::Png)
$g.Dispose();$bitmap.Dispose();$title.Dispose();$font.Dispose();$small.Dispose();$pen.Dispose()
