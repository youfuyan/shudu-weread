// Build a title index offline from Project Gutenberg's machine-readable catalogue.
// Input https://www.gutenberg.org/cache/epub/feeds/pg_catalog.csv.gz
const fs=require('node:fs'),zlib=require('node:zlib'),path=require('node:path');
const raw=zlib.gunzipSync(fs.readFileSync(process.argv[2])).toString('utf8');
if(!raw.startsWith('Text#,Type,Issued,Title,Language,Authors,'))throw Error('unexpected CSV schema');
let field='',fields=[],quoted=false,rows=[];
for(let i=0;i<raw.length;i++){
  const ch=raw[i];
  if(ch==='"'){
    if(quoted&&raw[i+1]==='"'){field+='"';i++}else quoted=!quoted;
  }else if(!quoted&&(ch===','||ch==='\n')){
    fields.push(field);field='';
    if(ch==='\n'){
      const [id,type,,title,lang,authors]=fields;
      if(/^\d+$/.test(id)&&type==='Text'&&title&&authors&&lang){
        rows.push([id,lang,title.split(/\r?\n/)[0],authors].map(v=>v.replace(/[\x00-\x1f]/g,' ').trim()).join('\t'));
      }
      fields=[];
    }
  }else field+=ch;
}
if(quoted||rows.length<60000)throw Error('incomplete metadata');
fs.writeFileSync(path.join(__dirname,'pg.tsv.gz'),zlib.gzipSync(rows.join('\n'),{level:9}));
console.log(rows.length,'titles,',rows.filter(v=>v.includes('\tzh\t')).length,'Chinese');
