namespace Insights.Presentation;

/// <summary>
/// [ADDED 2026-12-17, found by testers] In a wide chart that scrolls inside its own box, the page's script
/// places the tooltip from the box's edge and forgets how far the box has been scrolled, so the tooltip lands
/// outside the visible part. This small script runs after the page's own and moves a visible tooltip next to
/// the pointer (or the focused mark), only where the chart has been scrolled. Charts that do not scroll are
/// left alone. Pure string transform; the script is the same for every report and holds no data.
/// </summary>
public static class ScrolledTooltipInjector
{
    private const string Marker = "data-scrolled-tip-fix";

    // Spaces around every comparison: DOMPurify deletes a script that holds "a<b" (see ScriptComparisonSpacer).
    internal const string Script = """
        <script data-scrolled-tip-fix="1">
        (function(){
          function scrolled(el){
            for(var p=el.parentElement;p;p=p.parentElement){
              if(p===document.body||p===document.documentElement)return false;
              if(p.scrollLeft||p.scrollTop)return true;
            }
            return false;
          }
          function place(x,y){
            document.querySelectorAll('.tip').forEach(function(t){
              if(t.closest('.hr-panel'))return;
              var c=getComputedStyle(t);
              if(c.display==='none'||c.visibility==='hidden'||Number(c.opacity)===0||!t.textContent.trim())return;
              if(!t.__tipFixed){
                if(c.position!=='absolute'||!scrolled(t))return;
                t.__tipFixed=true;
              }
              t.style.position='fixed';t.style.right='auto';t.style.bottom='auto';t.style.margin='0';
              t.style.transform='none';t.style.left='0px';t.style.top='0px';
              var r=t.getBoundingClientRect(),w=document.documentElement.clientWidth,h=window.innerHeight;
              var left=x+14,top=y+14;
              if(left+r.width > w-8)left=x-r.width-14;
              if(top+r.height > h-8)top=y-r.height-14;
              t.style.left=(Math.max(8,left)-r.left)+'px';
              t.style.top=(Math.max(8,top)-r.top)+'px';
            });
          }
          ['pointerover','pointermove','mouseover','mousemove'].forEach(function(n){
            document.addEventListener(n,function(e){place(e.clientX,e.clientY);});
          });
          document.addEventListener('focusin',function(e){
            if(!e.target.getBoundingClientRect)return;
            var r=e.target.getBoundingClientRect();place(r.left+r.width/2,r.top);
          });
        })();
        </script>
        """;

    /// <summary>Added last in the body. No ".tip" tooltip or no body end: unchanged. Running it twice adds it once.</summary>
    public static string Inject(string html)
    {
        if (!html.Contains(".tip", StringComparison.Ordinal) || html.Contains(Marker, StringComparison.Ordinal))
            return html;

        var bodyClose = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return bodyClose < 0 ? html : html.Insert(bodyClose, Script);
    }
}
