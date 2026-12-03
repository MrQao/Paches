from pathlib import Path
from docx import Document
from docx.shared import Inches, Pt, RGBColor
from docx.oxml import OxmlElement
from docx.oxml.ns import qn

root = Path(__file__).resolve().parent
source = root / 'Paches_作品集项目全稿.txt'
doc = Document()
sec = doc.sections[0]
sec.page_width, sec.page_height = Inches(8.5), Inches(11)
sec.top_margin = sec.bottom_margin = sec.left_margin = sec.right_margin = Inches(1)
for name in ['Normal', 'Title', 'Subtitle', 'Heading 1', 'Heading 2', 'Footer']:
    st = doc.styles[name]
    st.font.name = 'Times New Roman'
    st.font.color.rgb = RGBColor(0, 0, 0)
    props = st.element.get_or_add_rPr()
    fonts = props.find(qn('w:rFonts'))
    if fonts is None:
        fonts = OxmlElement('w:rFonts'); props.append(fonts)
    for attr in ['asciiTheme', 'hAnsiTheme', 'eastAsiaTheme', 'cstheme']:
        fonts.attrib.pop(qn('w:' + attr), None)
    fonts.set(qn('w:eastAsia'), '宋体')
doc.styles['Normal'].font.size = Pt(12)
doc.styles['Normal'].paragraph_format.line_spacing = 1.1
doc.styles['Normal'].paragraph_format.space_after = Pt(6)
for name, size in [('Title',18),('Heading 1',15),('Heading 2',13),('Subtitle',12),('Footer',10)]:
    doc.styles[name].font.size = Pt(size)
for name in ['Heading 1','Heading 2']:
    pf=doc.styles[name].paragraph_format
    pf.keep_with_next=True; pf.space_before=Pt(12); pf.space_after=Pt(6)
for border in doc.styles['Title'].element.xpath('./w:pPr/w:pBdr/w:bottom'):
    border.set(qn('w:val'),'nil')
lines=source.read_text(encoding='utf-8').splitlines()
for i,line in enumerate(lines):
    if not line: continue
    if i==0: doc.add_paragraph(line,'Title')
    elif i==1: doc.add_paragraph(line,'Subtitle')
    elif line.startswith('## '): doc.add_paragraph(line[3:],'Heading 2')
    elif line.startswith('# '): doc.add_paragraph(line[2:],'Heading 1')
    else: doc.add_paragraph(line)
footer=sec.footer.paragraphs[0]
footer.alignment=1
r=footer.add_run()
fld=OxmlElement('w:fldSimple'); fld.set(qn('w:instr'),'PAGE'); r._r.addnext(fld)
doc.core_properties.title='Paches：AI 虚拟伙伴项目全稿'
doc.core_properties.subject='作品集素材初稿与换机交接'
doc.core_properties.author=''
out=root/'Paches_作品集项目全稿.docx'
doc.save(out)
print(f'Saved {out.name}; paragraphs={len(doc.paragraphs)}; source_chars={len(source.read_text(encoding="utf-8"))}')
