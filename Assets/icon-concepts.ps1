# Draws CLAUDIO icon concepts. Usage:
#   icon-concepts.ps1 -Sheet out.png          -> preview sheet of all concepts
#   icon-concepts.ps1 -Concept 2 -Ico out.ico -> multi-size .ico of one concept
param([string]$Sheet, [int]$Concept = 0, [string]$Ico, [int[]]$Concepts = @(1, 2, 3, 4), [string]$Png, [int]$Size = 256, [string]$Theme = "Vinyl",
      [string]$Label = "MP3", [string]$Color = "#E53935", [int]$Design = 1, [string]$FileSheet)

$FileTypes = [ordered]@{ MP3 = "#E53935"; FLAC = "#2F81F7"; WAV = "#43A047"; M4A = "#FF8F00"; AAC = "#F9C21A"; OGG = "#8E5CFF"; WMA = "#00A6A6"; AIFF = "#EC407A" }

# Round-C app icon per CLAUDIO theme (concept 20): disc, light accent, dark accent, rim.
# Paper is a light theme, but its icon keeps a dark disc so the white bars stay visible.
$ThemeIcons = @{
    Vinyl    = "#111111", "#FF5A4E", "#B71C1C", "#2A2A2A"
    Midnight = "#0D1117", "#6CB4FF", "#1F5FD0", "#263040"
    Forest   = "#0F140F", "#8FE07A", "#2E8B3A", "#263526"
    Amber    = "#0E0B06", "#FFC66B", "#E07800", "#2E2414"
    Neon     = "#120F1F", "#E2A4FF", "#7C4DFF", "#2F2850"
    Sunset   = "#1A1210", "#FFB03A", "#E53935", "#3A2A23"
    Steel    = "#141618", "#E8EEF2", "#6E8796", "#2E3236"
    Paper    = "#2A2824", "#E8584A", "#A8281D", "#D3CCBC"
}
Add-Type -AssemblyName System.Drawing

function RGB($hex, $a = 255) { $c = [System.Drawing.ColorTranslator]::FromHtml($hex); [System.Drawing.Color]::FromArgb($a, $c) }
function RoundRect($x, $y, $w, $h, $r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); $p
}
function Brush($hex, $a = 255) { New-Object System.Drawing.SolidBrush (RGB $hex $a) }

# Waveform bar heights shared by the concepts (0..1), shaped like a kick + tail.
$bars = 0.35, 0.6, 0.95, 0.75, 0.5, 0.85, 0.55, 0.3

function Draw-Concept([System.Drawing.Graphics]$g, [int]$n, [float]$s) {
    $f = $s / 256.0
    switch ($n) {
        1 { # Vinyl: black record, grooves, red label, light shine
            $g.FillEllipse((Brush "#111111"), 6*$f, 6*$f, 244*$f, 244*$f)
            if ($s -ge 32) {
                $pen = New-Object System.Drawing.Pen (RGB "#2E2E2E"), ([Math]::Max(1, 2.5*$f))
                foreach ($r in 112, 100, 88, 76, 66) { $g.DrawEllipse($pen, (128-$r)*$f, (128-$r)*$f, 2*$r*$f, 2*$r*$f) }
                $shine = New-Object System.Drawing.Pen (RGB "#FFFFFF" 40), ([Math]::Max(1, 10*$f))
                $g.DrawArc($shine, 30*$f, 30*$f, 196*$f, 196*$f, 200, 50)
            }
            $g.DrawEllipse((New-Object System.Drawing.Pen (RGB "#4A4A4A"), ([Math]::Max(1, 5*$f))), 8*$f, 8*$f, 240*$f, 240*$f)
            $g.FillEllipse((Brush "#E53935"), 80*$f, 80*$f, 96*$f, 96*$f)
            $g.FillEllipse((Brush "#111111"), 119*$f, 119*$f, 18*$f, 18*$f)
        }
        2 { # Wave record: dark tile, red record label, white waveform running through it
            $g.FillPath((Brush "#151515"), (RoundRect (8*$f) (8*$f) (240*$f) (240*$f) (52*$f)))
            $g.FillEllipse((Brush "#E53935"), 40*$f, 40*$f, 176*$f, 176*$f)
            $g.FillEllipse((Brush "#151515"), 116*$f, 116*$f, 24*$f, 24*$f)
            $bw = 16*$f; $gap = 9*$f; $x0 = 128*$f - (8*$bw + 7*$gap)/2
            for ($i = 0; $i -lt 8; $i++) {
                $h = [Math]::Max(2*$f, $bars[$i] * 150*$f)
                $x = $x0 + $i * ($bw + $gap)
                if ($i -eq 3 -or $i -eq 4) { continue } # leave the centre hole visible
                $g.FillPath((Brush "#FFFFFF"), (RoundRect $x (128*$f - $h/2) $bw $h ([Math]::Max(1, $bw/2))))
            }
        }
        3 { # Bars tile: red-to-amber tile with a white mirrored waveform
            $rect = New-Object System.Drawing.RectangleF (8*$f), (8*$f), (240*$f), (240*$f)
            $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, (RGB "#E53935"), (RGB "#FF8F3A"), 45
            $g.FillPath($grad, (RoundRect (8*$f) (8*$f) (240*$f) (240*$f) (52*$f)))
            $bw = 18*$f; $gap = 9*$f; $x0 = 128*$f - (8*$bw + 7*$gap)/2
            for ($i = 0; $i -lt 8; $i++) {
                $h = [Math]::Max(3*$f, $bars[$i] * 168*$f)
                $g.FillPath((Brush "#FFFFFF"), (RoundRect ($x0 + $i*($bw+$gap)) (128*$f - $h/2) $bw $h ([Math]::Max(1, $bw/2))))
            }
        }
        4 { # C + playhead: dark tile, thick red "C" arc, a waveform inside and a white playhead
            $g.FillPath((Brush "#151515"), (RoundRect (8*$f) (8*$f) (240*$f) (240*$f) (52*$f)))
            $pen = New-Object System.Drawing.Pen (RGB "#E53935"), (34*$f)
            $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
            $g.DrawArc($pen, 46*$f, 46*$f, 164*$f, 164*$f, 45, 270)
            $bw = 10*$f; $gap = 7*$f; $x0 = 94*$f
            for ($i = 0; $i -lt 6; $i++) {
                $h = [Math]::Max(2*$f, $bars[$i+1] * 84*$f)
                $g.FillPath((Brush "#FFFFFF" 230), (RoundRect ($x0 + $i*($bw+$gap)) (128*$f - $h/2) $bw $h ([Math]::Max(1, $bw/2))))
            }
            if ($s -ge 24) { $g.FillRectangle((Brush "#FFC107"), 140*$f, 70*$f, 5*$f, 116*$f) }
        }
        5 { # 4A Split: played bars red, unplayed grey, like the app's waveform
            $g.FillPath((Brush "#151515"), (RoundRect (8*$f) (8*$f) (240*$f) (240*$f) (52*$f)))
            $pen = New-Object System.Drawing.Pen (RGB "#E53935"), (34*$f)
            $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
            $g.DrawArc($pen, 46*$f, 46*$f, 164*$f, 164*$f, 45, 270)
            Draw-Bars $g $f 92 12 7 6 88 { param($cx) if ($cx -lt 133) { "#FF6A5E" } else { "#9A9A9A" } }
            $g.FillRectangle((Brush "#FFC107"), 131*$f, 66*$f, 6*$f, 124*$f)
        }
        6 { # 4B Round: dark disc, gradient C (amber -> red), white bars, yellow playhead
            $g.FillEllipse((Brush "#151515"), 6*$f, 6*$f, 244*$f, 244*$f)
            $rect = New-Object System.Drawing.RectangleF (30*$f), (30*$f), (196*$f), (196*$f)
            $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, (RGB "#FFB03A"), (RGB "#E53935"), 90
            $pen = New-Object System.Drawing.Pen $grad, (38*$f)
            $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
            $g.DrawArc($pen, 48*$f, 48*$f, 160*$f, 160*$f, 45, 270)
            Draw-Bars $g $f 94 11 7 6 84 { param($cx) "#FFFFFF" }
            if ($s -ge 24) { $g.FillRectangle((Brush "#FFC107"), 139*$f, 72*$f, 5*$f, 112*$f) }
        }
        7 { # 4C Inverted: red tile, black C, white bars, yellow playhead
            $rect = New-Object System.Drawing.RectangleF (8*$f), (8*$f), (240*$f), (240*$f)
            $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, (RGB "#F0473F"), (RGB "#B71C1C"), 60
            $g.FillPath($grad, (RoundRect (8*$f) (8*$f) (240*$f) (240*$f) (52*$f)))
            $pen = New-Object System.Drawing.Pen (RGB "#141414"), (34*$f)
            $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
            $g.DrawArc($pen, 46*$f, 46*$f, 164*$f, 164*$f, 45, 270)
            Draw-Bars $g $f 94 10 7 6 84 { param($cx) "#FFFFFF" }
            if ($s -ge 24) { $g.FillRectangle((Brush "#FFC107"), 140*$f, 70*$f, 5*$f, 116*$f) }
        }
        8 { # 4D Vinyl C: the C is a record arc with grooves and a red label edge
            $g.FillPath((Brush "#202020"), (RoundRect (8*$f) (8*$f) (240*$f) (240*$f) (52*$f)))
            $disc = New-Object System.Drawing.Pen (RGB "#0A0A0A"), (46*$f)
            $disc.StartCap = 'Round'; $disc.EndCap = 'Round'
            $g.DrawArc($disc, 50*$f, 50*$f, 156*$f, 156*$f, 45, 270)
            if ($s -ge 32) {
                $groove = New-Object System.Drawing.Pen (RGB "#3A3A3A"), ([Math]::Max(1, 2*$f))
                foreach ($r in 92, 84) { $g.DrawArc($groove, (128-$r)*$f, (128-$r)*$f, 2*$r*$f, 2*$r*$f, 50, 260) }
            }
            $label = New-Object System.Drawing.Pen (RGB "#E53935"), ([Math]::Max(1.5, 9*$f))
            $g.DrawArc($label, 69*$f, 69*$f, 118*$f, 118*$f, 50, 260)
            Draw-Bars $g $f 98 9 6 6 72 { param($cx) "#FFFFFF" }
            if ($s -ge 24) { $g.FillRectangle((Brush "#FFC107"), 138*$f, 78*$f, 5*$f, 100*$f) }
        }
        9 { # 2A Grooves: tile is a record with grooves, waveform across label and vinyl
            $g.FillPath((Brush "#151515"), (RoundRect (8*$f) (8*$f) (240*$f) (240*$f) (52*$f)))
            $g.FillEllipse((Brush "#0A0A0A"), 22*$f, 22*$f, 212*$f, 212*$f)
            if ($s -ge 32) {
                $groove = New-Object System.Drawing.Pen (RGB "#2C2C2C"), ([Math]::Max(1, 2*$f))
                foreach ($r in 98, 88, 78, 68) { $g.DrawEllipse($groove, (128-$r)*$f, (128-$r)*$f, 2*$r*$f, 2*$r*$f) }
            }
            $g.FillEllipse((Brush "#E53935"), 72*$f, 72*$f, 112*$f, 112*$f)
            Draw-Bars2 $g $f 8 14 8 150 @(3, 4) { param($i) "#FFFFFF" }
            $g.FillEllipse((Brush "#0A0A0A"), 119*$f, 119*$f, 18*$f, 18*$f)
        }
        10 { # 2B Split: yellow playhead, played bars white, unplayed dimmed
            $g.FillPath((Brush "#151515"), (RoundRect (8*$f) (8*$f) (240*$f) (240*$f) (52*$f)))
            $g.FillEllipse((Brush "#E53935"), 40*$f, 40*$f, 176*$f, 176*$f)
            Draw-Bars2 $g $f 8 16 9 150 @() { param($i) if ($i -lt 4) { "#FFFFFF" } else { "#F2A09A" } }
            $g.FillRectangle((Brush "#FFC107"), 125*$f, 40*$f, 6*$f, 176*$f)
        }
        11 { # 2C Round: round record, black rim, red label, white waveform
            $g.FillEllipse((Brush "#121212"), 6*$f, 6*$f, 244*$f, 244*$f)
            if ($s -ge 32) {
                $groove = New-Object System.Drawing.Pen (RGB "#2E2E2E"), ([Math]::Max(1, 2*$f))
                foreach ($r in 112, 102) { $g.DrawEllipse($groove, (128-$r)*$f, (128-$r)*$f, 2*$r*$f, 2*$r*$f) }
            }
            $g.FillEllipse((Brush "#E53935"), 36*$f, 36*$f, 184*$f, 184*$f)
            Draw-Bars2 $g $f 8 16 9 150 @(3, 4) { param($i) "#FFFFFF" }
            $g.FillEllipse((Brush "#121212"), 116*$f, 116*$f, 24*$f, 24*$f)
        }
        12 { # 2D Gradient: amber-to-red label, taller bars reaching past the edge
            $g.FillPath((Brush "#151515"), (RoundRect (8*$f) (8*$f) (240*$f) (240*$f) (52*$f)))
            $rect = New-Object System.Drawing.RectangleF (48*$f), (48*$f), (160*$f), (160*$f)
            $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, (RGB "#FFB03A"), (RGB "#E53935"), 90
            $g.FillEllipse($grad, 48*$f, 48*$f, 160*$f, 160*$f)
            Draw-Bars2 $g $f 8 15 9 196 @(3, 4) { param($i) "#FFFFFF" }
            $g.FillEllipse((Brush "#151515"), 117*$f, 117*$f, 22*$f, 22*$f)
        }
        13 { Draw-RoundC $g $f $s "#111111" "#FF5A4E" "#B71C1C" "#2A2A2A" }   # Vinyl
        14 { Draw-RoundC $g $f $s "#1A1210" "#FFB03A" "#E53935" "#3A2A23" }   # Sunset
        15 { Draw-RoundC $g $f $s "#0D1117" "#6CB4FF" "#1F5FD0" "#263040" }   # Midnight
        16 { Draw-RoundC $g $f $s "#120F1F" "#E2A4FF" "#7C4DFF" "#2F2850" }   # Neon
        20 { $t = $ThemeIcons[$Theme]; Draw-RoundC $g $f $s $t[0] $t[1] $t[2] $t[3] }
        30 { switch ($Design) { 2 { Draw-FileBadge $g $f $s $Label $Color } 3 { Draw-FileTile $g $f $s $Label $Color } 4 { Draw-FileLight $g $f $s $Label $Color } default { Draw-FileIcon $g $f $s $Label $Color } } }
    }
}

# File-type icon (concept 30): dark page with folded corner, the CLAUDIO C in the
# format's colour, and a coloured band with the format name. At 16/24 px the text
# can't be read, so the coloured band alone tells the formats apart.
function Draw-FileIcon($g, $f, $s, $label, $color) {
    $c = RGB $color
    $light = [System.Drawing.Color]::FromArgb(255, [int]($c.R + (255 - $c.R) * 0.35), [int]($c.G + (255 - $c.G) * 0.35), [int]($c.B + (255 - $c.B) * 0.35))
    $dark = [System.Drawing.Color]::FromArgb(255, [int]($c.R * 0.72), [int]($c.G * 0.72), [int]($c.B * 0.72))

    # Page outline with a folded top-right corner.
    $x0 = 36; $x1 = 220; $y0 = 12; $y1 = 244; $fold = 52; $r = 16
    $page = New-Object System.Drawing.Drawing2D.GraphicsPath
    $page.AddLine(($x0 + $r)*$f, $y0*$f, ($x1 - $fold)*$f, $y0*$f)
    $page.AddLine(($x1 - $fold)*$f, $y0*$f, $x1*$f, ($y0 + $fold)*$f)
    $page.AddLine($x1*$f, ($y0 + $fold)*$f, $x1*$f, ($y1 - $r)*$f)
    $page.AddArc(($x1 - 2*$r)*$f, ($y1 - 2*$r)*$f, 2*$r*$f, 2*$r*$f, 0, 90)
    $page.AddArc($x0*$f, ($y1 - 2*$r)*$f, 2*$r*$f, 2*$r*$f, 90, 90)
    $page.AddArc($x0*$f, $y0*$f, 2*$r*$f, 2*$r*$f, 180, 90)
    $page.CloseFigure()
    $g.FillPath((Brush "#1C1C1C"), $page)

    # Coloured band (bigger at small sizes, where it's the only cue).
    $small = $s -lt 32
    $bandTop = $(if ($small) { 118 } elseif ($s -lt 48) { 146 } else { 160 })
    $g.SetClip($page)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush $c), 0, $bandTop*$f, $s, ($y1 - $bandTop + 4)*$f)
    $g.ResetClip()

    # Fold triangle and outline.
    $tri = New-Object System.Drawing.Drawing2D.GraphicsPath
    $tri.AddPolygon([System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF (($x1 - $fold)*$f), ($y0*$f)),
        (New-Object System.Drawing.PointF (($x1 - $fold)*$f), (($y0 + $fold)*$f)),
        (New-Object System.Drawing.PointF ($x1*$f), (($y0 + $fold)*$f))))
    $g.FillPath((Brush "#444444"), $tri)
    $g.DrawPath((New-Object System.Drawing.Pen (RGB "#5A5A5A"), ([Math]::Max(1, 5*$f))), $page)

    if (-not $small -and $s -ge 48) {
        # Mini round C in the format's colour, with symmetric bars and the yellow playhead.
        $cx = 124; $cy = 90; $R = 38; $st = 19
        $rect = New-Object System.Drawing.RectangleF (($cx - $R - $st)*$f), (($cy - $R - $st)*$f), ((2*$R + 2*$st)*$f), ((2*$R + 2*$st)*$f)
        $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $light, $dark, 90
        $pen = New-Object System.Drawing.Pen $grad, ($st*$f)
        $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
        $g.DrawArc($pen, ($cx - $R)*$f, ($cy - $R)*$f, 2*$R*$f, 2*$R*$f, 45, 270)
        $hs = 0.45, 0.75, 1.0; $bw = 5; $gap = 4; $mid = 5; $maxH = 40
        for ($i = 0; $i -lt 3; $i++) {
            $h = $hs[$i] * $maxH; $off = $mid + (2 - $i) * ($bw + $gap)
            foreach ($x in ($cx - $off - $bw), ($cx + $off)) {
                $g.FillPath((Brush "#FFFFFF"), (RoundRect ($x*$f) (($cy - $h/2)*$f) ($bw*$f) ($h*$f) ([Math]::Max(0.5, $bw*$f/2))))
            }
        }
        $g.FillRectangle((Brush "#FFC107"), ($cx - 1.5)*$f, ($cy - 27)*$f, 3*$f, 54*$f)
    }

    if (-not $small) {
        # Format name, sized to fit the band; dark text on light colours (e.g. yellow).
        $lum = 0.299 * $c.R + 0.587 * $c.G + 0.114 * $c.B
        $textBrush = $(if ($lum -gt 170) { Brush "#1A1A1A" } else { Brush "#FFFFFF" })
        $band = New-Object System.Drawing.RectangleF ($x0*$f), ($bandTop*$f), (($x1 - $x0)*$f), (($y1 - $bandTop - 4)*$f)
        $em = $band.Height * 0.62
        $font = New-Object System.Drawing.Font "Segoe UI", $em, ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
        $size = $g.MeasureString($label, $font)
        if ($size.Width -gt $band.Width * 0.9) {
            $em = $em * ($band.Width * 0.9) / $size.Width
            $font = New-Object System.Drawing.Font "Segoe UI", $em, ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
        }
        $fmt = New-Object System.Drawing.StringFormat
        $fmt.Alignment = 'Center'; $fmt.LineAlignment = 'Center'
        $g.TextRenderingHint = 'AntiAliasGridFit'
        $g.DrawString($label, $font, $textBrush, $band, $fmt)
    }
}

function Lighter($c, $t) { [System.Drawing.Color]::FromArgb(255, [int]($c.R + (255 - $c.R) * $t), [int]($c.G + (255 - $c.G) * $t), [int]($c.B + (255 - $c.B) * $t)) }
function Darker($c, $t) { [System.Drawing.Color]::FromArgb(255, [int]($c.R * (1 - $t)), [int]($c.G * (1 - $t)), [int]($c.B * (1 - $t))) }
function Hex($c) { "#{0:X2}{1:X2}{2:X2}" -f $c.R, $c.G, $c.B }

# Centred label text that fits the box; dark text on light colours.
function Draw-Label($g, $label, [System.Drawing.RectangleF]$box, $textHex, $fill = 0.62) {
    $em = $box.Height * $fill
    $font = New-Object System.Drawing.Font "Segoe UI", $em, ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
    $size = $g.MeasureString($label, $font)
    if ($size.Width -gt $box.Width * 0.9) {
        $em = $em * ($box.Width * 0.9) / $size.Width
        $font = New-Object System.Drawing.Font "Segoe UI", $em, ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
    }
    $fmt = New-Object System.Drawing.StringFormat
    $fmt.Alignment = 'Center'; $fmt.LineAlignment = 'Center'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.DrawString($label, $font, (Brush $textHex), $box, $fmt)
}
function TextOn($c) { if ((0.299 * $c.R + 0.587 * $c.G + 0.114 * $c.B) -gt 170) { "#1A1A1A" } else { "#FFFFFF" } }

# Design 2 "Badge": the app's round C in the format's colour, with a name tag below.
function Draw-FileBadge($g, $f, $s, $label, $color) {
    $c = RGB $color
    $g.TranslateTransform(24*$f, 0); $g.ScaleTransform(0.8125, 0.8125)
    Draw-RoundC $g $f $s "#111111" (Hex (Lighter $c 0.35)) (Hex (Darker $c 0.25)) "#2A2A2A"
    $g.ResetTransform()
    $tagTop = $(if ($s -lt 32) { 176 } else { 168 })
    $tag = RoundRect (34*$f) ($tagTop*$f) (188*$f) ((250 - $tagTop)*$f) (18*$f)
    $g.FillPath((New-Object System.Drawing.SolidBrush $c), $tag)
    $g.DrawPath((New-Object System.Drawing.Pen (RGB "#111111"), ([Math]::Max(1, 6*$f))), $tag)
    if ($s -ge 32) { Draw-Label $g $label (New-Object System.Drawing.RectangleF (34*$f), ($tagTop*$f), (188*$f), ((250 - $tagTop)*$f)) (TextOn $c) 0.66 }
}

# Design 3 "Tile": coloured rounded tile, small white C mark on top, big format name.
function Draw-FileTile($g, $f, $s, $label, $color) {
    $c = RGB $color
    $rect = New-Object System.Drawing.RectangleF (8*$f), (8*$f), (240*$f), (240*$f)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, (Lighter $c 0.25), (Darker $c 0.2), 90
    $g.FillPath($grad, (RoundRect (8*$f) (8*$f) (240*$f) (240*$f) (48*$f)))
    $text = TextOn $c
    if ($s -ge 32) {
        $pen = New-Object System.Drawing.Pen (RGB $text), (16*$f)
        $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
        $g.DrawArc($pen, 98*$f, 34*$f, 60*$f, 60*$f, 45, 270)
        $g.FillRectangle((Brush "#FFC107"), 126*$f, 46*$f, 4*$f, 36*$f)
        Draw-Label $g $label (New-Object System.Drawing.RectangleF (8*$f), (112*$f), (240*$f), (118*$f)) $text 0.62
    } else {
        $pen = New-Object System.Drawing.Pen (RGB $text), (40*$f)
        $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
        $g.DrawArc($pen, 62*$f, 62*$f, 132*$f, 132*$f, 45, 270)
    }
}

# Design 4 "Light page": Windows-style white page, coloured C and coloured format name.
function Draw-FileLight($g, $f, $s, $label, $color) {
    $c = RGB $color
    $x0 = 36; $x1 = 220; $y0 = 12; $y1 = 244; $fold = 52; $r = 14
    $page = New-Object System.Drawing.Drawing2D.GraphicsPath
    $page.AddLine(($x0 + $r)*$f, $y0*$f, ($x1 - $fold)*$f, $y0*$f)
    $page.AddLine(($x1 - $fold)*$f, $y0*$f, $x1*$f, ($y0 + $fold)*$f)
    $page.AddLine($x1*$f, ($y0 + $fold)*$f, $x1*$f, ($y1 - $r)*$f)
    $page.AddArc(($x1 - 2*$r)*$f, ($y1 - 2*$r)*$f, 2*$r*$f, 2*$r*$f, 0, 90)
    $page.AddArc($x0*$f, ($y1 - 2*$r)*$f, 2*$r*$f, 2*$r*$f, 90, 90)
    $page.AddArc($x0*$f, $y0*$f, 2*$r*$f, 2*$r*$f, 180, 90)
    $page.CloseFigure()
    $g.FillPath((Brush "#FAFAFA"), $page)
    $tri = New-Object System.Drawing.Drawing2D.GraphicsPath
    $tri.AddPolygon([System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF (($x1 - $fold)*$f), ($y0*$f)),
        (New-Object System.Drawing.PointF (($x1 - $fold)*$f), (($y0 + $fold)*$f)),
        (New-Object System.Drawing.PointF ($x1*$f), (($y0 + $fold)*$f))))
    $g.FillPath((Brush "#DCDCDC"), $tri)
    $g.DrawPath((New-Object System.Drawing.Pen (RGB "#A8A8A8"), ([Math]::Max(1, 5*$f))), $page)
    $big = $s -ge 32
    $cx = 128; $cy = $(if ($big) { 98 } else { 140 }); $R = $(if ($big) { 42 } else { 52 }); $st = $(if ($big) { 22 } else { 34 })
    $rect = New-Object System.Drawing.RectangleF (($cx - $R - $st)*$f), (($cy - $R - $st)*$f), ((2*$R + 2*$st)*$f), ((2*$R + 2*$st)*$f)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, (Lighter $c 0.2), (Darker $c 0.15), 90
    $pen = New-Object System.Drawing.Pen $grad, ($st*$f)
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $g.DrawArc($pen, ($cx - $R)*$f, ($cy - $R)*$f, 2*$R*$f, 2*$R*$f, 45, 270)
    if ($big) {
        $g.FillRectangle((Brush "#F2A900"), ($cx - 2)*$f, ($cy - 30)*$f, 4*$f, 60*$f)
        Draw-Label $g $label (New-Object System.Drawing.RectangleF ($x0*$f), (164*$f), (($x1 - $x0)*$f), (70*$f)) (Hex (Darker $c 0.1)) 0.72
    }
}

# 4B refined: round disc, gradient C, mirror-symmetric bars and a centred playhead.
function Draw-RoundC($g, $f, $s, $bg, $c1, $c2, $rim) {
    $g.FillEllipse((Brush $bg), 4*$f, 4*$f, 248*$f, 248*$f)
    $g.DrawEllipse((New-Object System.Drawing.Pen (RGB $rim), ([Math]::Max(1, 4*$f))), 6*$f, 6*$f, 244*$f, 244*$f)

    # One shared centre: disc, C, bars and playhead are all concentric.
    $R = 78; $stroke = 38
    $cx = 128; $cy = 128

    $rect = New-Object System.Drawing.RectangleF (($cx - $R - $stroke)*$f), (($cy - $R - $stroke)*$f), ((2*$R + 2*$stroke)*$f), ((2*$R + 2*$stroke)*$f)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, (RGB $c1), (RGB $c2), 90
    $pen = New-Object System.Drawing.Pen $grad, ($stroke*$f)
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $g.DrawArc($pen, ($cx - $R)*$f, ($cy - $R)*$f, 2*$R*$f, 2*$R*$f, 45, 270)

    # Mirror-symmetric bars around the playhead.
    $heights = 0.42, 0.72, 1.0
    $bw = 9; $gap = 6; $mid = 8; $maxH = 84
    for ($i = 0; $i -lt 3; $i++) {
        $h = [Math]::Max(3, $heights[$i] * $maxH)
        $off = $mid + (2 - $i) * ($bw + $gap)
        foreach ($x in ($cx - $off - $bw), ($cx + $off)) {
            $g.FillPath((Brush "#FFFFFF"), (RoundRect ($x*$f) (($cy - $h/2)*$f) ($bw*$f) ($h*$f) ([Math]::Max(1, $bw*$f/2))))
        }
    }
    if ($s -ge 24) { $g.FillPath((Brush "#FFC107"), (RoundRect (($cx - 2.5)*$f) (($cy - 56)*$f) (5*$f) (112*$f) ([Math]::Max(0.5, 2.5*$f)))) }
}

# Bars centred on the icon; $skip = bar indexes left out (to keep the centre hole visible).
function Draw-Bars2($g, $f, $count, $bw, $gap, $maxH, [int[]]$skip, [scriptblock]$colorAt) {
    $x0 = 128 - ($count * $bw + ($count - 1) * $gap) / 2
    for ($i = 0; $i -lt $count; $i++) {
        if ($skip -contains $i) { continue }
        $h = [Math]::Max(3, $bars[$i] * $maxH)
        $x = $x0 + $i * ($bw + $gap)
        $g.FillPath((Brush (& $colorAt $i)), (RoundRect ($x*$f) ((128 - $h/2)*$f) ($bw*$f) ($h*$f) ([Math]::Max(1, $bw*$f/2))))
    }
}

# Centred rounded bars: start x, bar width, gap, count, max height (all in 256-px units).
function Draw-Bars($g, $f, $x0, $bw, $gap, $count, $maxH, [scriptblock]$colorAt) {
    for ($i = 0; $i -lt $count; $i++) {
        $h = [Math]::Max(2, $bars[$i + 1] * $maxH)
        $x = $x0 + $i * ($bw + $gap)
        $color = & $colorAt ($x + $bw / 2)
        $g.FillPath((Brush $color), (RoundRect ($x*$f) ((128 - $h/2)*$f) ($bw*$f) ($h*$f) ([Math]::Max(1, $bw*$f/2))))
    }
}

function Render-Png([int]$n, [int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    Draw-Concept $g $n $s
    $g.Dispose()
    if (($n -ge 13 -and $n -le 16) -or $n -eq 20) { Mirror-Centre $bmp ($s * 57 / 256.0) }
    $bmp
}

# Makes everything inside the C (bars + playhead) exactly mirror-symmetric, pixel for pixel:
# copies the left half onto the right and the top half onto the bottom.
function Mirror-Centre([System.Drawing.Bitmap]$bmp, [double]$radius) {
    $W = $bmp.Width; $c = ($W - 1) / 2.0; $r2 = $radius * $radius
    for ($y = 0; $y -lt $W; $y++) {
        for ($x = [int][Math]::Ceiling($c); $x -lt $W; $x++) {
            $dx = $x - $c; $dy = $y - $c
            if ($dx*$dx + $dy*$dy -lt $r2) { $bmp.SetPixel($x, $y, $bmp.GetPixel($W - 1 - $x, $y)) }
        }
    }
    for ($y = [int][Math]::Ceiling($c); $y -lt $W; $y++) {
        for ($x = 0; $x -lt $W; $x++) {
            $dx = $x - $c; $dy = $y - $c
            if ($dx*$dx + $dy*$dy -lt $r2) { $bmp.SetPixel($x, $y, $bmp.GetPixel($x, $W - 1 - $y)) }
        }
    }
}

if ($FileSheet) {
    # Rows = designs; each row shows every format large on dark, then 32 and 16 px on white (like Explorer).
    $names = "A  Page with band", "B  Badge", "C  Tile", "D  Light page"
    $big = 84; $cell = 104; $rowH = 196; $W = 40 + 8 * $cell; $H = 52 + 4 * $rowH
    $bmp = New-Object System.Drawing.Bitmap $W, $H
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'ClearTypeGridFit'
    $g.Clear((RGB "#0C0C0C"))
    $font = New-Object System.Drawing.Font "Segoe UI Semibold", 13
    $g.DrawString("CLAUDIO file-type icons  -  large, then 32 / 16 px on a white Explorer background", $font, (Brush "#FFFFFF"), 20, 12)
    for ($d = 1; $d -le 4; $d++) {
        $y = 48 + ($d - 1) * $rowH
        $g.DrawString($names[$d - 1], $font, (Brush "#FFFFFF"), 20, $y)
        $g.FillRectangle((Brush "#FFFFFF"), 20, $y + 124, 8 * $cell, 62)
        $k = 0
        foreach ($t in $FileTypes.Keys) {
            $x = 20 + $k * $cell
            $script:Design = $d; $script:Label = $t; $script:Color = $FileTypes[$t]
            $ic = Render-Png 30 $big; $g.DrawImage($ic, $x + 10, $y + 30, $big, $big); $ic.Dispose()
            $ic = Render-Png 30 32; $g.DrawImage($ic, $x + 14, $y + 139, 32, 32); $ic.Dispose()
            $ic = Render-Png 30 16; $g.DrawImage($ic, $x + 62, $y + 147, 16, 16); $ic.Dispose()
            $k++
        }
    }
    $g.Dispose()
    $bmp.Save($FileSheet, [System.Drawing.Imaging.ImageFormat]::Png)
}

if ($Png) { $b = Render-Png $Concept $Size; $b.Save($Png, [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose() }

# One icon image in the classic ICO bitmap format: BITMAPINFOHEADER (height doubled),
# 32-bit BGRA rows bottom-up, then a 1-bit AND mask (all zero: transparency comes from alpha).
function Convert-ToIconDib([System.Drawing.Bitmap]$b) {
    $w = $b.Width; $h = $b.Height
    $ms = New-Object System.IO.MemoryStream; $bw = New-Object System.IO.BinaryWriter $ms
    $maskStride = [int]([Math]::Ceiling($w / 32.0) * 4)
    $bw.Write([UInt32]40); $bw.Write([Int32]$w); $bw.Write([Int32]($h * 2))
    $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]0)
    $bw.Write([UInt32]($w * $h * 4 + $maskStride * $h))
    $bw.Write([Int32]0); $bw.Write([Int32]0); $bw.Write([UInt32]0); $bw.Write([UInt32]0)
    for ($y = $h - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $w; $x++) {
            $c = $b.GetPixel($x, $y)
            $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A)
        }
    }
    $bw.Write((New-Object byte[] ($maskStride * $h)))
    $bw.Flush()
    ,$ms.ToArray()
}

if ($Ico) {
    $sizes = 16, 24, 32, 48, 64, 256
    # Classic uncompressed bitmaps for 16-64 px (what Explorer's desktop and older code paths
    # expect), PNG only for the 256 px image (the standard Vista+ format for that size).
    $pngs = foreach ($s in $sizes) {
        $b = Render-Png $Concept $s
        if ($s -ge 256) { $ms = New-Object System.IO.MemoryStream; $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $data = $ms.ToArray() }
        else { $data = Convert-ToIconDib $b }
        $b.Dispose()
        ,$data
    }
    $fs = [System.IO.File]::Create($Ico); $bw = New-Object System.IO.BinaryWriter $fs
    $bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
    $off = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]; $d = $pngs[$i]; $dim = $(if ($s -ge 256) { 0 } else { $s })
        $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]$d.Length); $bw.Write([UInt32]$off); $off += $d.Length
    }
    foreach ($d in $pngs) { $bw.Write($d) }
    $bw.Close()
}

if ($Sheet) {
    $names = @{ 1 = "1  Vinyl (current)"; 2 = "2  Wave record"; 3 = "3  Bars tile"; 4 = "4  C + playhead";
                5 = "4A  Split"; 6 = "4B  Round"; 7 = "4C  Inverted"; 8 = "4D  Vinyl C";
                9 = "2A  Grooves"; 10 = "2B  Split"; 11 = "2C  Round"; 12 = "2D  Gradient";
                13 = "Vinyl"; 14 = "Sunset"; 15 = "Midnight"; 16 = "Neon" }
    $colW = 330; $W = 20 + $Concepts.Count * $colW; $H = 470
    $sheetBmp = New-Object System.Drawing.Bitmap $W, $H
    $g = [System.Drawing.Graphics]::FromImage($sheetBmp)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'ClearTypeGridFit'
    $g.Clear((RGB "#0C0C0C"))
    $font = New-Object System.Drawing.Font "Segoe UI Semibold", 13
    $small = New-Object System.Drawing.Font "Segoe UI", 9
    $g.DrawString("CLAUDIO icon concepts  -  big, then 48 / 32 / 16 px on dark and light taskbars", $font, (Brush "#FFFFFF"), 20, 12)
    for ($k = 0; $k -lt $Concepts.Count; $k++) {
        $n = $Concepts[$k]
        $x = 20 + $k * $colW
        $g.DrawString($names[$n], $font, (Brush "#FFFFFF"), $x, 48)
        $big = Render-Png $n 220; $g.DrawImage($big, $x + 30, 80); $big.Dispose()
        foreach ($row in @(@{ Y = 318; Bg = "#202020" }, @{ Y = 390; Bg = "#E8E8E8" })) {
            $g.FillRectangle((Brush $row.Bg), $x, $row.Y, 290, 60)
            $sx = $x + 14
            foreach ($s in 48, 32, 16) {
                $ic = Render-Png $n $s
                $g.DrawImage($ic, $sx, $row.Y + (60 - $s) / 2, $s, $s); $ic.Dispose()
                $sx += $s + 26
            }
        }
    }
    $g.Dispose()
    $sheetBmp.Save($Sheet, [System.Drawing.Imaging.ImageFormat]::Png)
}
