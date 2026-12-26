# Vitrio

<p align="center"><img src="Assets/icon-256.png" width="96" alt="Vitrio icon"></p>

<p align="center">
<b>شوف جهازك وتحكّم فيه، لويندوز 10/11</b> — شاشة فوق اللعبة (حرارة، FPS، بنغ)، تشخيص لسبب اللاغ وهبوط الفريمات، تحكّم بالكرت والمراوح، وخلفيات متحركة. مجاني.
</p>

<p align="center" dir="ltr">
<b>See and control your gaming PC, on Windows 10/11</b> — in-game overlay (temps, FPS, ping), plain-language diagnosis of lag and FPS drops, graphics card and fan control, and live wallpapers. Free.
</p>

<p align="center">
<a href="../../releases/latest"><b>⬇️ تحميل / Download Vitrio.exe</b></a><br><br>
<a href="../../releases"><img src="https://img.shields.io/github/downloads/Majedalali1/Vitrio/total?label=downloads" alt="Downloads"></a>
</p>

<p align="center"><b><a href="#العربية">العربية</a></b> · <b><a href="#english">English</a></b></p>

---

## العربية

<p align="center"><img src="docs/home.png" width="860" alt="الصفحة الرئيسية"></p>

<p align="center"><img src="docs/hud-horizontal.png" alt="الشاشة فوق اللعبة، بالعرض"></p>

| الشاشة فوق اللعبة ونصيحتها | تقرير بعد كل جلسة |
|---|---|
| ![الشاشة فوق اللعبة](docs/hud-vertical.png) | ![تقرير الجلسة](docs/report.png) |
| **خلفيات متحركة** | **ساعات اللعب والجلسات** |
| ![الخلفيات](docs/wall.png) | ![الجلسات](docs/sessions.png) |
| **مختبر الإعدادات** | **صحة الجهاز** |
| ![مختبر الإعدادات](docs/panel-lab.png) | ![صحة الجهاز](docs/panel-health.png) |
| **الشكل والألوان** | **شاشة الموبايل** |
| ![الشكل والألوان](docs/panel-look.png) | <img src="docs/phone-page.png" width="260" alt="شاشة الموبايل"> |

<sub>الأرقام والألعاب بالصور للعرض بس.</sub>

### شو بيعمل؟
- **فوق اللعبة:** حرارة الكرت والمعالج، نسبة الحمل %، الواط، سرعة الكلوك، **FPS** مع زمن الفريم و**1% low**، سرعة النت رفع/تنزيل، **البنغ**، التذبذب (jitter) وضياع الحزم.
- **ليش البنغ عالي؟** بيقلك بالاسم أي برنامج عم ياكل النت (تحديث، تورنت، ستريم…)، أو إذا السبب الـ VPN، أو الراوتر/الواي فاي، أو مزوّد الخدمة (ISP).
- **ليش الفريمات نازلة؟** بيفرّق بين: الكرت واصل حدّه (GPU-bound)، المعالج واصل حدّه (CPU-bound)، ذاكرة الكرت VRAM أو الرام مليانة، أو حرارة عالية وعم يصير throttling — وبيعطيك نصيحة شو تعمل.
- **مدير الرام والـ VRAM:** بيوريك مين آكل الذاكرة وبتقدر تسكّر البرامج من نفس الشاشة.
- **الشكل:** طولي أو عرضي، ألوان قابلة للتعديل وثيمات جاهزة (نيون، أحمر غيمنغ، ماتريكس، ذهبي…).
- بيكتشف اللعبة لحاله وبيطلع وقت تلعب بس (أو دايماً، أو مطفي).

#### الجديد بنسخة 3.2
- **الزجاج بياخد لون يلي وراه**: صار ياخد لون النوافذ المفتوحة ورا البرنامج، مو بس سطح المكتب. الألوان مغبّشة والصورة ما بتطلع من جهازك وما بتنحفظ، ووقت اللعب بيوقف لحاله. بتقدر تطفيه من الإعدادات: «ياخد لون النوافذ يلي وراه».
- **لعبك يوم بيوم**: الساعات صارت مكتوبة فوق كل يوم من آخر 7 أيام. اكبس على اليوم بتشوف شو لعبت فيه، وقديش، ومن أي ساعة لأي ساعة.
- **القوائم صارت زجاج**: قائمة اللغة وباقي القوائم ونتائج البحث ولوحة الألوان صارت بنفس شكل البرنامج.
- **مواقيت الصلاة لأي مدينة بالعالم**: اكتب اسم مدينتك بأي لغة، أو اكبس «حدّد موقعي». إذا جهازك على توقيت سوريا بتضل مواقيت درعا متل ما هي، وغير هيك اختار مدينتك من صفحة «التنبيهات».
- **طريقة الحساب على كيفك**: البرنامج بيختار طريقة بلدك لحاله، وبتقدر تغيّرها، وتختار العصر الحنفي، وتزيد أو تنقّص دقايق لتطابق مسجدك.
- **بلّغ عن مشكلة**: زر جديد بصفحة «عام». بيجهّز البلاغ مع رقم النسخة وآخر خطأ، وبتشوفه كامل قبل ما تبعته. ما بينبعت شي لحاله.
- **بحث أسهل**: بتلاقي الإعداد حتى لو كتبته بلا همزة أو بالهاء بدل التاء المربوطة.

#### الجديد بنسخة 3.1
- **لعبتك بأول صفحة**: صورة اللعبة الحقيقية جنب اسمها، مع زر «العب». الصورة بتيجي من Steam اللي عندك.
- **لعبة جديدة؟** أول ما يخلص تنزيلها بتطلع صورتها لحالها. وإذا اللعبة من متجر تاني وما إلها صورة، بتحط إنت وحدة بكبسة.
- **زجاج أصفى**: خلفية سطح مكتبك صارت تبين أوضح من ورا البرنامج، والكتابة بتضل تنقرا على أي خلفية.
- **الوضع الليلي أهدى**: خف اللون الأخضر، والحواف بتضوي بس وين الماوس.
- **الرئيسية مرتبة أكتر**: كل رقم جنب اسمه ومعه خط لآخر 10 دقايق، ورسمة للعبك بآخر 7 أيام، والتنبيهات بتطلع بس إذا في شي بدو انتباهك.
- تصليح: وقت اللعب صار ينحسب للعبة الصح بس (وقت ELDEN RING كان ينحسب كمان على NIGHTREIGN).
- تصليح: البرنامج صار يعرف إن اللعبة شغالة حتى لو عليها حماية من الغش.

#### الجديد بنسخة 3.0
- **اسم وشعار جداد**: GameHUD صار اسمه Vitrio. إعداداتك وسجلك وخلفياتك ومحادثاتك بيضلّوا متل ما هن، وما بدك تعمل شي.
- **واجهة زجاجية**: خلفية سطح مكتبك بتبين من ورا البرنامج، والحواف بتكسر الضو متل الزجاج. بتخف أو بتطفي من الإعدادات، وما بتشتغل إلا والنافذة مفتوحة.
- **ألوان من الشعار الجديد**: إذا بتحب الألوان القديمة، اختار ثيم «بنفسجي» وبترجع بكبسة.
- **المراوح والمضخة بأمان**: إذا وقع البرنامج أو علّق أو تسكّر بالقوة، حارس صغير بيرجّع مراوح البورد وكرت الشاشة لإعدادها الأصلي لحاله. قبل هيك كانت تضل على آخر سرعة.
- **البرنامج ما عاد يختفي لحاله**: ويندوز كان يسكّره بعد 3 أيام تشغيل، أو أول ما ينتقل الجهاز عالبطارية.
- **خلفيات Wallpaper Engine**: صار فيك تنقل المشاهد وصفحات الويب كمان، والبرنامج بيعملهن فيديو بيعيد حاله.
- **حذف خلفية**: من البرنامج نفسه، وبتروح عسلة المحذوفات.
- **التحديث بيكمّل من وين وقف** إذا انقطع النت.
- تصليح: ترحيب اللعبة صار يطلع حتى لو التنبيهات مطفية.

#### الجديد بنسخة 2.3
- **ثلاث لغات**: عربي عامي، عربي فصحى، وإنكليزي. بتبدّلها من زر «اللغة» تحت القائمة أو من الإعدادات، وكل شي بيتغيّر: الصفحات، والشريط، والويدجت، وشاشة الموبايل، والتنبيهات.
- **شو الجديد قبل ما تحدّث**: لما تطلع نسخة جديدة بتقرأ ميزاتها بالبرنامج بلغتك، وما بينزل شي لتكبس «نزّل وحدّث».
- **المساعد** بيجاوبك باللغة اللي مختارها للبرنامج.
- تعديلات صغيرة: خانة البحث بالمكتبة أوضح، والنصوص الطويلة ما عادت تنقص بالأزرار.

#### الجديد بنسخة 2.2
- **خلفيات متحركة**: فيديو أو GIF أو صورة لحد 8K و240 إطار، لكل شاشة لحالها. بتتجمد بس تفتح أي برنامج، وبتوقف كلياً وقت اللعب، فما بتاخد شي من أداء اللعبة.
- **15 خلفية جاهزة** مرسومة 3D على كرتك، من 720p لـ 4K ومن 60 لـ 240 إطار: مدينة فوق الغيوم، غابة، محيط، عاصفة، شارع مطر، شفق، وغيرهم. بترسمها مرة وبتضل عندك فيديو.
- **حرّك صورتك**: حط أي صورة، وبيلاقي لحاله السما والنار والشجر وبيحركهم.
- **ألوان البرنامج على كيفك**: دائرة ألوان وثيمات جاهزة، ورمز بتبعته لصاحبك ليصير عنده نفس الشكل.
- **ترحيب باللعبة**: بس تفتح لعبة بينزل من فوق شريط باسمها وصورتها وبألوانها. ما بياخد الماوس ولا الكيبورد، وفيك تطفيه.
- **المساعد**: بتختار الموديل، وبيرسم دواير على الصورة ليدلّك وين، ومحادثاتك بتنحفظ لكل لعبة وما بتنحذف إلا إذا حذفتها انت.
- **نسخة احتياطية من كل إعداداتك** بملف واحد، وبترجّعها بكبسة.

#### الجديد بنسخة 2.1
- **مساعد اللعب (جيميناي، مجاني)**: اكبس Ctrl+Shift+A وانت عم تلعب، بياخد صورة للعبة وبيطلعلك شات على جنب الشاشة بيشرحلك اللغز، نقطة ضعف البوس، أو وين تروح. بيدوّر بويكي اللعبة لحاله إذا احتاج، وفيك تختار تلميح أو شرح أو الحل كامل. كل واحد بيحط مفتاحه المجاني من AI Studio. ما بيشتغل شي بالخلفية.

#### الجديد بنسخة 2.0
- **تصميم جديد**: ست أقسام بالجنب (الرئيسية، الألعاب، الأداء، النظام، الشكل، الإعدادات) وكل قسم صفحاته تبويبات فوق، وبحث عن أي إعداد بـ Ctrl+K.
- **وضع ليلي ونهاري**: داكن، فاتح، أو حسب ويندوز، وزر سريع بالجنب.
- **صفحة رئيسية**: حرارة الكرت والمعالج والرام والبنق، آخر لعبة بزر «العب»، بروفايل الكرت بكبسة، وكل شي بدو انتباهك.
- **نسخ ملفات الحفظ**: بيلاقي وين بتحفظ كل لعبة، بيعمل نسخة لحاله كل ما تفتحها (وحدة كل نص ساعة بالكتير، آخر 15 نسخة)، وبترجّع أي نسخة بكبسة.
- **التنظيف**: الملفات المؤقتة، كاش تحديثات ويندوز، تقارير الأعطال، تثبيتات NVIDIA القديمة، السلة، وبقايا البرامج المحذوفة (بتروح عالسلة).
- **المضخة**: بتنعرف من سرعتها (فوق 2500 RPM) وما بتنزل تحت 60%. المداخل الفاضية صارت سطر واحد، وزر «مين هاد؟» بيشغّل الفان 100% خمس ثواني لتعرفه.
- **اختبار ثبات تقيل**: بيشغّل ذاكرة الكرت كمان وبيسحب واط أكتر.

#### الجديد بنسخة 1.9
- **مكتبة الألعاب:** كل ألعابك من Steam وEpic وUbisoft وGOG وEA وRockstar (وأي لعبة بتضيفها بإيدك) بكروت مع صورها وساعات لعبك. كبسة بتشغّلها، واللانشر بيفتح لحاله وقت اللعبة بتحتاجه.
- **مراوح الكيس والمضخة:** المراوح الموصولة على البورد بسرعة ثابتة أو منحنى حسب حرارة المعالج أو الكرت، مع حد أدنى لكل فان وحماية (90° للمعالج / 85° للكرت = 100%). بترجع للبيوس لما تطفيه أو يتسكّر البرنامج.
- **اختبار ثبات للأوفركلوك:** بيشغّل الكرت على آخره (Direct3D 11) وبيفحص نتايج حساباته كل 3 ثواني، ومعه المعالج إذا بدك.
- **برامج الإقلاع:** صارت تبيّن المهام المجدولة كمان، وبتعلّم الزبالة (برنامجها انمسح) وبتنظفها بكبسة.
- **إصلاحات:** البروفايل ما عاد ينعرض «مطبّق» بعد إعادة التشغيل لما الكرت يكون رجع للأصلي (فبروفايل اللعب صار يتطبّق صح)، تعديل مراوح البروفايل المطبّق بيوصل فوراً، والضغط على اسم ويدجت ما عاد يطلّع غلط.

#### الجديد بنسخة 1.8
- **الكرت (أوفركلوك ومراوح) لكروت NVIDIA:** حد الاستهلاك، زيادة تردد الكرت والذاكرة، حد أقصى للتردد (أبرد وأهدى)، والمراوح تلقائي أو ثابتة أو على منحنى بتسحب نقاطه. 3 بروفايلات (هادي، عادي، أداء)، تطبيق تلقائي مع الإقلاع ووقت اللعب، وحماية: إذا علّق الجهاز بعد أوفركلوك ما بيتطبّق بالإقلاع الجاي. كله عن طريق مكتبة NVIDIA الرسمية (NVML)، وما في تحكم بالفولت.
- **ويدجتات سطح المكتب:** قد ما بدك منها، 8 أشكال (لوحة كاملة، ساعة، مواقيت الصلاة، عدّادات، أشرطة، الشبكة، البطاريات، شريط رفيع) و5 ستايلات، مع ألوان وحجم وشفافية وخط وشو يظهر بكل وحدة، ومعاينة مباشرة بتبويب «الويدجت».

#### الجديد بنسخة 1.4
- **تحكم بالتحميل من الموبايل:** وقّف تحميل أي متجر مؤقتاً أو كمّله، و«طفّي الكمبيوتر لما يخلص التحميل». محمي برمز من 6 أرقام (5 محاولات غلط بتقفله 10 دقايق).
- **الرابط من برا صار أوضح:** البرنامج بيجرّب الرابط بنفسه من الإنترنت وبيقلّك إذا شغّال، وبيسجّل التفاصيل بملف `tunnel.log`. وصفحة الموبايل صارت أصبر على النت البطيء.

#### الجديد بنسخة 1.3
- **شاشة الموبايل من أي مكان:** رابط https سري عبر Cloudflare، بيفتح على نت الموبايل أو أي واي فاي، بدون حساب وبدون تعديل بالراوتر. والصفحة بتعرض أرقام بس.
- **تحميلات المتاجر:** لما Steam أو Epic أو Battle.net أو EA أو Ubisoft أو GOG أو Xbox ينزّل، بتشوف قديش نزل والسرعة، وبستيم كمان اسم اللعبة والنسبة والوقت الباقي. بتطلع بالـHUD وباللوحة وعلى الموبايل، وبيوصلك تنبيه لما يخلص.
- **ساعات اللعب:** آخر ساعة، الجلسة، اليوم، آخر 7 أيام، 30 يوم، سنة، ومن أول التثبيت، مع أكتر لعبة لعبتها بكل فترة.

#### الجديد بنسخة 1.2
- **مختبر الإعدادات:** جرّب إعداد قبل وبعد (A/B) وبيقلّك بالأرقام قديش فرق بالفريمات والـ1% low والتقطيع.
- **شاشة الموبايل:** امسح QR وشوف الحرارة والفريمات والبينغ على موبايلك (على نفس الواي فاي بس، ما في شي بيطلع عالإنترنت).
- **وضع اللعب التلقائي:** أولوية عالية للعبة، وتجميد برامج التنزيل والبرامج اللي بتختارها وقت اللعب، وبيرجّعهم بعدها.
- **كاشف التقطيع + تقرير الجلسة + تقرير أسبوعي:** شو سبب كل تقطيع، وملخص بعد كل جلسة، ومقارنة مع المرة الماضية.
- **صحة الجهاز ومستشار الترقية:** هل القطع صارت أسخن من قبل؟ صحة الـSSD، وأي قطعة فعلاً حادّة أداءك.
- **فحص الجهاز بكبسة:** الشاشة على الكرت؟ على أعلى Hz؟ EXPO؟ Game Bar؟ HAGS؟ وبيصلّح اللي بينصلّح.
- **النت:** فحص سرعة، تنبيه لما سيرفر اللعبة مزدحم، والبينغ لسيرفر اللعبة نفسه، و**دمج خطّين نت** لتنزيل أسرع (Steam والمتصفح).
- **أدوات:** البرامج اللي بتشتغل مع ويندوز، وتنظيف كاش الشيدرات.
- **إيقاف كل التنبيهات** بكبسة، والـHUD **ما بيبين بالتسجيل والبث والسكرينشوت**.
- **تحديث تلقائي:** لما تطلع نسخة جديدة هون، البرنامج بيقلّك وبيحدّث حاله بكبسة.

### اختصارات الكيبورد
| الاختصار | شو بيعمل |
|---|---|
| `Ctrl+Shift+O` | تلقائي ← دايماً ظاهر ← مطفي |
| `Ctrl+Shift+D` | تفاصيل أكتر / أقل |
| `Ctrl+Shift+L` | طولي / عرضي |
| `Ctrl+Shift+G` | اعتبر البرنامج الحالي لعبة (أو شيله) |
| `Ctrl+Shift+H` | فتح لوحة التحكم |
| `Ctrl+Shift+B` | مختبر الإعدادات: تجربة A ثم B |

### المتطلبات
- ويندوز 10 أو 11 (64-bit).
- صلاحيات المسؤول (رح يطلب UAC) — لازمة لقراءة الحساسات وحساب الـ FPS عبر ETW.
- لحرارة المعالج: تعريف **PawnIO** من <https://pawnio.eu>.
- **ملاحظة:** هي نافذة شفافة فوق اللعبة، مش حقن داخل اللعبة — يعني بتشتغل بوضع **Borderless / Windowed Fullscreen**، مش بالـ Exclusive Fullscreen.

### التشغيل
نزّل `Vitrio.exe` من صفحة [Releases](../../releases/latest) وشغّله — ملف واحد، ما بدو تنصيب ولا .NET.

---

## English

<p align="center"><img src="docs/en/home.png" width="860" alt="Home page"></p>

| The HUD and its advice | Play time and sessions |
|---|---|
| ![HUD with advice](docs/en/hud.png) | ![Sessions](docs/en/sessions.png) |
| **Live wallpapers** | **Settings lab** |
| ![Wallpapers](docs/en/wall.png) | ![Settings lab](docs/en/lab.png) |
| **PC health** | **Look and colours** |
| ![PC health](docs/en/health.png) | ![Look and colours](docs/en/look.png) |

<sub>The numbers and games in the pictures are examples.</sub>

### What it does
- **In-game overlay:** GPU/CPU temperature, load %, power (W), clocks, **FPS** with frame time and **1% low**, network up/down, **ping**, jitter and packet loss.
- **High-ping diagnosis:** names the app that's eating your bandwidth (updates, torrents, streams…), or points at your VPN, router/Wi-Fi, or ISP.
- **Low-FPS advice:** tells GPU-bound vs CPU-bound vs VRAM/RAM full vs thermal throttling apart, and suggests what to do.
- **RAM/VRAM app manager:** see which apps use memory and close them right from the panel.
- **Looks:** vertical or horizontal layout, custom colors and presets.
- Auto-detects games and shows only while you play (or always, or off).

#### New in 3.2
- **The glass takes the colour of what's behind it**: the windows open behind the program too, not only the desktop. The colours are blurred, the picture never leaves your PC and isn't saved, and it stops by itself while you play. You can switch it off in the settings: “Takes the colour of the windows behind it”.
- **Your play time, day by day**: the hours are now written over each of the last 7 days. Click a day to see what you played, for how long, and from when to when.
- **Menus made of glass**: the language menu, the other menus, the search results and the colour picker now match the rest of the program.
- **Prayer times for any city in the world**: type your city's name in any language, or press “Find my city”. If your PC is on Syria time, the Daraa times stay as they are; otherwise choose your city on the Alerts page.
- **Worked out your way**: the program picks your country's method by itself. You can change it, choose the Hanafi Asr, and add or take away minutes to match your mosque.
- **Report a problem**: a new button on the General page. It prepares the report with the version and the last error, and you see all of it before you send it. Nothing is sent by itself.
- **Easier search**: in Arabic you find a setting even if you leave out the hamza or write ه for ة.

#### New in 3.1
- **Your game on the first page**: its real picture next to its name, with a Play button. The picture comes from the Steam on your own PC.
- **A new game?** Its picture shows up by itself as soon as the download is done. If a game from another store has none, add one with a click.
- **Clearer glass**: your desktop wallpaper shows through much better, and the text stays readable on any wallpaper.
- **A calmer dark look**: less green, and the edges only light up under the mouse.
- **A tidier home page**: every number next to its name with a line for the last 10 minutes, a chart of your last 7 days, and alerts only when something needs you.
- Fixed: play time now goes to the right game only (time in ELDEN RING was also counted for NIGHTREIGN).
- Fixed: the program now sees that a game is running even if it has an anti-cheat.

#### New in 3.0
- **New name and icon**: GameHUD is now called Vitrio. Your settings, history, wallpapers and chats stay as they are, and there's nothing you need to do.
- **Glass look**: your desktop wallpaper shows through the program, and its edges bend the light like real glass. Make it lighter or switch it off in Settings. It only runs while the window is open.
- **Colours from the new icon**: if you prefer the old ones, pick the “Purple” theme and they're back in one click.
- **Safer fans and pump**: if the program crashes, hangs or is forced to close, a small guard gives the motherboard's and the graphics card's fans back to their own control by itself. Before, they stayed at their last speed.
- **It no longer disappears by itself**: Windows used to close it after 3 days, or as soon as the PC ran on battery.
- **Wallpaper Engine wallpapers**: scenes and web pages can be brought over too. The program turns them into looping videos.
- **Delete a wallpaper**: right in the program; it goes to the Recycle Bin.
- **Updates continue where they stopped** when the connection drops.
- Fixed: the game welcome now shows even with alerts switched off.

#### New in 2.3
- **Three languages**: Syrian Arabic, formal Arabic and English. Switch with the “Language” button under the menu or in Settings, and everything follows: the pages, the HUD, the widgets, the phone screen and the alerts.
- **What's new before you update**: when a new version is out you read what it brings inside the program, in your language, and nothing is downloaded until you click “Download and update”.
- **The assistant** answers in the language you chose for the program.
- Small touches: a clearer search box in the library, and long texts no longer get cut off in buttons.

#### New in 2.2
- **Live wallpapers**: video, GIF or picture, up to 8K and 240 fps, per screen. They freeze while any program is open and stop completely during a game, so games lose nothing.
- **15 ready-made wallpapers** drawn in 3D on your own card, 720p to 4K and 60 to 240 fps: a city above the clouds, a forest, an ocean, a storm, a rainy street, northern lights and more. Drawn once, then kept as a video.
- **Bring your picture to life**: drop any picture in; it finds the sky, fire and plants by itself and moves them.
- **Your own colours**: a colour wheel, ready themes, and a code that gives a friend the same look.
- **Game welcome**: when a game starts, a panel with its name, cover and colours drops in from the top. It never takes the mouse or keyboard, and can be switched off.
- **Assistant**: pick the model, circles on the screenshot show you where, and chats are kept per game until you delete them yourself.
- **One-file backup** of all your settings, restored in one click.

#### New in 2.1
- **Game assistant (Gemini, free)**: press Ctrl+Shift+A in a game; it takes a screenshot of the game and opens a chat on the side of the screen that explains the puzzle, the boss's weak points, or where to go. It looks things up in the game's Fandom wiki when it needs to, and you choose hint / explain / full solution. Everyone uses their own free AI Studio key. Nothing runs in the background.

#### New in 2.0
- **New design**: six sections in the sidebar (Home, Games, Performance, System, Look, Settings), each with its pages as tabs on top, plus search for any setting with Ctrl+K.
- **Dark and light mode**: dark, light, or follow Windows, with a quick toggle in the sidebar.
- **Home page**: GPU/CPU temperature, RAM and ping at a glance, the last game with a Play button, the GPU profile in one click, and anything that needs you.
- **Save backups**: finds where each game saves, copies it automatically whenever the game starts (at most every 30 minutes, newest 15 kept), and restores any copy in one click.
- **Clean-up**: temp files, the Windows Update cache, crash dumps, old NVIDIA installers, the Recycle Bin, and folders left by uninstalled programs (sent to the Recycle Bin).
- **Pump**: recognised by its speed (over 2500 RPM) and never set below 60%. Empty fan headers fold into one line, and «Who's this?» runs a fan at 100% for 5 seconds so you can tell which it is.
- **Heavy stability test**: works the video memory too, for a higher power draw.

#### New in 1.9
- **Game library:** every installed game from Steam, Epic, Ubisoft, GOG, EA and Rockstar (plus any you add by hand) as cover cards with your play time. One click plays it; the store opens only when the game needs it.
- **Case and pump fans:** motherboard fan headers on a fixed speed or a curve driven by CPU or GPU temperature, with a per-fan floor and a safety override (CPU 90° / GPU 85° = 100%). Back to the BIOS when switched off or when Vitrio closes, crashes or hangs (since 3.0 a small guard process sees to that).
- **Overclock stability test:** full GPU load through Direct3D 11 with the results checked every 3 seconds, optionally with all CPU cores.
- **Startup apps:** now include scheduled tasks, flag left-overs whose program is gone, and clean them in one click.
- **Fixes:** a profile no longer shows as applied after a restart put the card back to stock (so the in-game profile now kicks in), fan edits on the active profile apply at once, and clicking a widget's name no longer throws an error.

#### New in 1.8
- **GPU tuning (NVIDIA):** power limit, core and memory clock offsets, a max-clock cap (cooler and quieter), and fans on auto, a fixed speed or a draggable curve. Three profiles (quiet, normal, performance), applied at startup and/or while gaming, with a crash guard that skips an overclock at the next boot if the PC went down. All through NVIDIA's documented NVML library; no voltage control.
- **Desktop widgets:** as many as you like, 8 kinds (dashboard, clock, prayer times, gauges, bars, network, batteries, slim bar) and 5 styles, each with its own colors, size, opacity, font and contents, edited with a live preview on the new Widgets page.

#### New in 1.4
- **Download control from the phone:** pause/resume any store download and "shut down when downloads finish", protected by a 6-digit code (5 wrong tries lock it for 10 minutes).
- **Remote link self-test:** the app opens its own public link over the internet and says whether it works; details go to `tunnel.log`. The phone page copes better with slow connections.

#### New in 1.3
- **Phone screen from anywhere:** a secret https link through a Cloudflare quick tunnel — works on mobile data or any Wi-Fi, no account, no router setup. The page only shows numbers.
- **Store downloads:** Steam, Epic, Battle.net, EA, Ubisoft, GOG and Xbox downloads with amount and speed; for Steam also the game, percent and time left. Shown in the HUD, the panel and on the phone, with a notification when done.
- **Play time:** last hour, session, today, last 7 / 30 days, last year and since install, with the top game for each.

#### New in 1.2
- **Settings lab:** A/B-test one game setting and get the real difference in FPS, 1% low and stutters.
- **Phone screen:** scan a QR code to see temps, FPS and ping on your phone (local network only — nothing goes to the internet).
- **Auto game mode:** High priority for the game; background downloaders and apps you pick are frozen while you play and resumed afterwards.
- **Stutter detector, session report and weekly report:** the cause of each hitch, a summary after every session, and a comparison with last time.
- **Hardware health & upgrade advisor:** are parts running hotter than they used to, SSD health, and which part actually limits your FPS.
- **One-click system check:** display on the GPU, max refresh rate, EXPO/XMP, Game Bar capture, HAGS — with safe fixes.
- **Network:** speed test, busy-game-server alert, ping to the game's own server, and **dual-network downloads** (spread Steam/browser downloads over two internet lines).
- **Tools:** startup apps manager and shader-cache cleanup.
- **Turn off all alerts** in one switch, and the HUD is **hidden from recordings, streams and screenshots**.
- **Auto-update:** new releases here are offered in the app and installed with one click.

### Hotkeys
| Hotkey | Action |
|---|---|
| `Ctrl+Shift+O` | Auto → Always → Off |
| `Ctrl+Shift+D` | More / fewer details |
| `Ctrl+Shift+L` | Vertical / horizontal |
| `Ctrl+Shift+G` | Mark / unmark current app as a game |
| `Ctrl+Shift+H` | Open control panel |
| `Ctrl+Shift+B` | Settings lab: run A, then B |

### Requirements
- Windows 10/11 x64.
- Administrator rights (UAC prompt) — needed for hardware sensors and ETW-based FPS.
- CPU temperatures need the **PawnIO** driver: <https://pawnio.eu>.
- **Note:** Vitrio is a transparent overlay window, not an injected hook, so it works in **borderless / windowed fullscreen**, not exclusive fullscreen.

### Install
Grab `Vitrio.exe` from [Releases](../../releases/latest) and run it — single self-contained file, no installer or .NET needed.

### Build from source
Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```

The exe lands in `publish/Vitrio.exe`.

For UI work without UAC (no CPU temps / FPS), build with `-p:NoAdmin=true`; `Vitrio.exe --shots <dir>` saves screenshots of the HUD and panels.

---

## Credits
- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (LibreHardwareMonitorLib) — MPL-2.0
- [Microsoft.Diagnostics.Tracing.TraceEvent](https://github.com/microsoft/perfview) — MIT
- [PawnIO](https://pawnio.eu) — CPU sensor driver (installed separately)
- [QRCoder](https://github.com/codebude/QRCoder) — MIT
- The wallpaper "City above the clouds" is drawn from scratch by Vitrio's own code, after the look of a clip shared by @toggleops
- Speed test uses Cloudflare's public endpoints (speed.cloudflare.com)
- Remote phone link uses [cloudflared](https://github.com/cloudflare/cloudflared) (Apache-2.0), downloaded from Cloudflare's GitHub releases and checked against its published SHA-256 the first time you switch it on

## License
[MIT](LICENSE)
