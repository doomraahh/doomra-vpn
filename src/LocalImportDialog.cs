using System;
using System.Drawing;
using System.Windows.Forms;
namespace Luna {
 internal sealed class LocalImportDialog : ClientDialog {
  readonly TextBox name=new TextBox(),content=new TextBox();
  readonly Label summary;
  readonly DialogButton import;
  ImportResult preview;
  internal ImportResult Result {get;private set;}
  internal string ProfileName {get;private set;}
  internal LocalImportDialog(string profileName,bool activeConnection)
   :base("Импорт подписки","Локальный профиль",692,548,608,472) {
   name.Text=profileName;name.MaxLength=48;name.AccessibleName="Название импортируемого профиля";
   Note("Название профиля",22,84,648,24);
   Field(name,22,111,648,40);
   Note("Содержимое",22,160,132,26,AnchorStyles.Top|AnchorStyles.Left);
   var formats=Note("URI, Base64, Xray JSON или Clash YAML · до 4 МиБ",260,160,410,26,AnchorStyles.Top|AnchorStyles.Right);
   formats.TextAlign=ContentAlignment.MiddleRight;
   content.Multiline=true;content.AcceptsReturn=true;content.AcceptsTab=false;
   content.WordWrap=true;content.ScrollBars=ScrollBars.Vertical;
   content.MaxLength=Subscriptions.Limit;content.AccessibleName="Текст подписки";
   Field(content,22,190,648,182,Stretch);
   summary=Note("",22,380,648,57,AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right);
   summary.AccessibleName="Результат проверки";
   var help=Note(activeConnection?"Импорт сменит профиль и отключит текущий VPN.":"Для обновления локального профиля импортируйте его ещё раз.",
    22,437,648,42,AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right);
   if(activeConnection) help.ForeColor=Palette.Checking;
   var file=ActionButton("Из файла…",22,488,117,false,AnchorStyles.Left|AnchorStyles.Bottom);
   var cancel=ActionButton("Отмена",236,488,104);cancel.DialogResult=DialogResult.Cancel;
   var validate=ActionButton("Проверить",348,488,144);
   import=ActionButton("Импортировать",500,488,170,true);
   file.Click+=delegate {ChooseFile();};
   validate.Click+=delegate {ValidateContent();};
   import.Click+=delegate {Commit();};
   CancelButton=cancel;
   content.TextChanged+=delegate {ResetReview();};
   ResetReview();
   Shown+=delegate {content.Focus();};
  }
  void ResetReview() {
   preview=null;import.Enabled=false;
   summary.ForeColor=Palette.Muted;
   summary.Text=content.TextLength==0?"Вставьте текст или выберите файл.":"Нажмите «Проверить», чтобы увидеть состав подписки.";
  }
  void ReportError(string message) {
   summary.ForeColor=Palette.Light?LightPalette.Unavailable:Color.FromArgb(245,155,158);
   summary.Text=message;
  }
  internal bool ChooseFile() {
   using(var picker=new OpenFileDialog {Title="Выберите файл подписки",Filter="Подписки (*.txt;*.json;*.yaml;*.yml;*.conf)|*.txt;*.json;*.yaml;*.yml;*.conf|Все файлы (*.*)|*.*",CheckFileExists=true,Multiselect=false,RestoreDirectory=true}) {
    if(picker.ShowDialog(this)!=DialogResult.OK) return false;
    try {content.Text=LocalSubscriptionImport.ReadFile(picker.FileName);ValidateContent();return true;}
    catch(SafeException e) {preview=null;import.Enabled=false;ReportError(e.Message);return false;}
   }
  }
  internal void SetContent(string text) {content.Text=text;}
  internal bool CanImport {get {return import.Enabled;}}
  internal void ValidateContent() {
   preview=LocalSubscriptionImport.ParseText(content.Text);
   summary.Text="Серверов: "+preview.Servers.Count+". Отклонено: "+preview.Errors.Count+". Повторов: "+preview.DuplicateCount+".";
   if(preview.Servers.Count==0) summary.Text+=" "+(preview.Errors.Count>0?preview.Errors[0]:"Поддерживаемые серверы не найдены.");
   else if(preview.Errors.Count>0) summary.Text+=" Будут импортированы только распознанные серверы.";
   import.Enabled=preview.Servers.Count>0;
   if(!import.Enabled) ReportError(summary.Text);
   else summary.ForeColor=preview.Errors.Count>0?Palette.Checking:Palette.Light?LightPalette.Available:Color.FromArgb(125,206,157);
  }
  internal void Commit() {
   if(!CanImport || preview==null) return;
   try {ProfileName=ProfileStore.CleanName(name.Text);} catch(SafeException e) {ReportError(e.Message);name.Focus();return;}
   Result=preview;DialogResult=DialogResult.OK;
  }
 }
}
