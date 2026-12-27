"""Readable names and groups from the game's object names."""
import re

GROUPS = ['Seats', 'Tables', 'Beds', 'Storage', 'Kitchen', 'Bathroom', 'Lamps', 'Electronics', 'Decoration', 'Kids', 'Hobby', 'Garage', 'Garden', 'Medical',
          'School', 'Prison', 'Camping', 'Food', 'Books', 'Small things', 'Building parts', 'Other']

# First match wins; on the readable name, in lower case.
RULES = [
    ('Decoration', r'^((big|small|medium) (frame|painting)|painting|picture|framed photo|drawing frame|poster|signs?\b|graffiti|magnet|rug|rolled rug|cushion|vase|glass float)'),
    ('Building parts', r'window(?! (cleaner|squeegee))|fire ?place|chimney|\bbeam|pillar|pilar|\bcolumn|stair|banister|railing|\brails?\b(?! ?road)|radiator|\bpipe|\barch\b|archway|vent\b|ventilation|extractor|duct|'
                       r'drainpipe|porch|veranda|pergola|balcony|decking|deck\b(?! chair)|hatch|shutter|electric.* (box|meter|wire)|outlet|socket|light ?switch|switch|smoke detector|fuse|ledge|divider|wood trim|trim\b|corridor|guard ?booth|\bboards?\b plank|support|strut|rafter|rope cutting|broken tiles|tile\b|jalousie|heater a\b|post fitting|power line|power pole|catwalk'),
    ('Camping', r'\bcamp|tent\b|sleeping|windbreaker|canoe|paddle|log (seating|chair|sofa|table|bed)|log\b|marshmallow|fishing|cooler box|campfire|mess tin|stake|cornhole|ring toss|hammock|foldup table|poke stick|firewood|kindling|jerry ?can|flask|totem|bear ?trap|net with side'),
    ('Prison', r'\bcell\b|restraint|handcuff|asylum|visitation|prison|barbed|inmate|metal detector|belt barrier|parking barrier|keypad|contraband|torture'),
    ('Medical', r'medic|infirmary|syringe|bandage|stethoscope|wheelchair|operating|embalming|morgue|dental|first aid|aspirin|ibuprofen|paracetamol|anti ?allergy|bone saw|commode|\bvial|organs|pill\b|surgical|sweets pill'),
    ('School', r'student|teacher|blackboard|chalk ?board|\bchalk|library|school|whiteboard|lecture|rostrum|globe(?! bar)|abacus|scoreboard|basketball|locker|trophy|tropy|team logo|banner|pennants|flag\b|pencil ?case|gym (?!bench|rack|mirror)|bookshelving|noticeboard|notice board|atlas'),
    ('Kids', r'\btoy|teddy|\bdoll|crib|pushchair|baby|nursery|princess|plush|rocking horse|kids?\b|child|puzzle|\bbear\b|space ?(shuttle|cat)|cozy ?coupe|robot|rubber duck|duck\b|spaceship|space helmet|magic wand|shape box|bean bag|sippy|glow dark|moo ?box|train\b|model train|yo ?yo|pinwheel|bunny|pirate|cardboard space|boat bed|canopy bed|float a|night light|ball rack'),
    ('Hobby', r'guitar|drum|piano|\bamp\b|pedal ?board|mic\b|mic stand|instrument|dart|pool|chess|board game|gym|dumb|kettle ?bell|barbell|weight|treadmill|rowing|spin ?bike|yoga|exercise|punching|easel|paint ?brush|palette|sketch|art book|canvas|sculpt|arcade|sewing|seamstress|thread ?spool|fabric|mannequin|telescope|game console|gaming|gamer|kiri|skittle|baseball|football|soccer|tennis|metronome|zither|zitar|air brush|cat (tower|tunnel|scratch|shelf|stairs|bed|cushion|string|ball)|scratch post|playing card|vinyl|typewriter|jukebox|pull ?up|backboard|yarn|craft|4track|crystal ball|tarot'),
    ('Lamps', r'lamp|\blight|chandelier|candel|candle|bulb|lantern|floodlight|searchlight|fairy light|florescent|celling light'),
    ('Bathroom', r'toilet|bath|shower|towel|soap|shampoo|conditioner|tooth ?(brush|paste)|urinal|hand dryer|loofah|deodorant|aftershave|perfume|make ?up|mascara|lip ?(stick|gloss)|cosmetic|washing ?hands|plunger|hair ?dryer|straightener|face wash|sink\b(?!.*kitchen)|\btap\b|cleaning cart'),
    ('Books', r'\bbook|books?\b|magazine|notebook|newspaper|brochure|menu\b|p ?book|\bbinder|folder|document|letter\b|letters\b|paper ?(stack|tablet)|notepad|\bmap\b|blueprint|diary'),
    ('Food', r'apple|banana|pineapple|tomato|courgette|potato|onion|garlic|pumpkin|carrot|chil+i|\bbread(?! ?(bin|knife))|toast\b|tigerbread|baguette|burger|sausage|steak|\begg|cheese|butter|milk|juice|sugar|flour|\bsalt\b(?! lamp)|pepper\b(?!.*(mill|shaker))|ketchup|mayo|mustard|syrup|sauce|vinegar|cake|donut|doughnut|cookie|biscuit|pretzel|pie\b|pie ?(slice|cut)|chip\b|chips|noodle|pizza|soda|\bcan\b(?! holder)|food ?can|tuna|canned|cereal|candy|honey|spice|seasoned|garlic|herb|dried|mint|rosemary|thyme|sage|lavend|fish|meat|sandwich|waffle(?! maker)|fruit|coffee pot|tea ?tin|drink(?!.*(machine|dispenser|fridge))|bottle|wine|whisk(e)?y|liquor bottle|beer|water bottle|protein|crackle|cigar|mushroom'),
    ('Kitchen', r'kitchen|fridge|freezer|refrigerator|oven|stove|\bhob\b|cooker|microwave|toaster|kettle|dishwasher|\bpot\b(?!.*(plant|paint|clay|flower|palm|fern|fig))|\bpan\b|\bwok\b|\bplate|\bbowl|\bcup\b|\bcups?\b|mug|tea ?cup|saucer|glass\b(?! float)|teapot|jug|\bfork|spoon|knife|cutlery|spatula|ladle|whisk|tongs|chopping|cutting ?board|napkin|tray|jar\b|colander|collander|mixer|mixing|cleaver|blender|coffee (machine|maker|press|holder)|food storage|counter\b|worktable|fryer|griddle|cash register|diner|slush|straw\b|cake ?stand|cooking|moka|air fryer|water ?cooler|worktop|mortar|pestle|bus ?tub|oven ?glove|vending|drink|dispenser|placemat|coaster|tea towel|grill\b(?!.*bbq)|convection|shaker|mill\b|scissors|dome|scales|egg timer|pottery|serving|stacked'),
    ('Seats', r'chair|sofa|couch|bench|stool|armchair|\bseat|ottoman|pouf|booth|recliner|\bpew'),
    ('Beds', r'\bbed\b(?!.*(table|side|lamp|cushion))|mattress|bunk'),
    ('Tables', r'table\b|\bdesk\b|desk ?top|sideboard|side ?board|workbench'),
    ('Storage', r'shelf|shelv|shelves|book ?case|cabinet|cupboard|wardrobe|drawer|dresser|storage|chest|trunk|crate|\bbox|boxes|locker|rack\b|clothes rail|pantry|kallax|suitcase|basket|bin\b(?!.*(trash|garbage|bathroom|wheelie))|safe\b|coat ?(rack|stand|hanger)|hanger|shoe ?box|barrel|closet|commode|pallet|bag\b(?!.*(sleep|clean|trash|punch))|jewell?ery|console table|wall unit|pack\b|\bcase'),
    ('Electronics', r'\btv\b|television|monitor|\bpc\b|computer|laptop|keyboard|mouse\b(?! ?(trap|toy))|printer|\bphone|telephone|radio|speaker|stereo|console|remote|projector|clock|fan\b|heater|vacuum|washing machine|dryer|iron\b|washer|camera|dictaphone|oscilloscope|vcr|vhs|dvd|screen|tablet\b(?! stone)|smartphone|atm\b|card reader|boiler|air con|ac unit|siren|antenna|headphones|media|call bell|old pc'),
    ('Garage', r'car\b|prius|bus\b|bicycle|bike|tool|hammer|wrench|spanner|screwdriver|\bsaw\b|hand ?saw|drill|sander|\baxe|chisel|clamp|vice\b|plier|\bnail|screw|paint|varnish|spray|caulk|cone|gas (can|cylinder|bottle)|cylinder|propane|oil can|tyre|tire|wheel\b|ladder|\bplank|lumber|bolts?\b|bollard|traffic|road ?(block|sign)|speed|stop ?sign|number ?plate|lp (arizona|california|utah|new)|forklift|tape\b|measuring|spirit level|extinguisher|fire ?(hose|blanket|bell|alarm|exit|switch)|gear|\bcog|rope|hook\b|wire ?pile|insulation|dumpster|garage|hydrant|trolley|\bcart\b|hose\b|machine|gun ?case|jigsaw|wood shaving|plyboard|igniter|charcoal|step ?ladder|utility|substation|thinner|coal\b|umbrella stand'),
    ('Garden', r'garden|plant|tree|bush|shrub|hedge|grass|flower|fern|\bivy|palm|leaf|leaves|rock\b|rocks|stone\b(?! tablet)|fence|gate\b|bbq|barbe|lawn|watering|shovel|spade|rake|hoe\b|pitchfork|wheelbarrow|wheelie|gnome|fountain|mailbox|bird ?(feeder|house|bath)|pine|poplar|willow|maple bush|oak|corn|vine|trellis|umbrella|swing|picnic|playground|pot plant|philodendron|alocasia|anthurium|balsam|cactus|fiddle|peperomia|snake|weaping|terrarium|wild ginger|poppy|allium|dandelion|branch|twig|stick\b|stump|dog (crate|bed)|flamingo|patio|pool float|privet|clover|daisy|meadow|cane'),
    ('Decoration', r'picture|painting|poster|frame|photo|rug\b|carpet|\bmat\b|mat[t]?\b|runner|vase|urn|mirror|curtain|blind|cushion|pillow|blanket|throw|cloth\b|statue|bust|ornament|sculpture|head\b|clock|sign\b|signs|graffiti|sticker|magnet|dream ?catcher|antler|crucifix|medal|sword|lance|halb|mask|anchor|ship|float|egg base|amethyst|quartz|fossil|arrowhead|crystal|flag|drawing|polaroid|plaque|tablecloth|elephant|valence|screen|display|life ring|canopic|globe|tapestry|neon|totem|\bpot\b|clay'),
    ('Small things', r'.'),
]
WORDS = {'celling': 'ceiling', 'collander': 'colander', 'florescent': 'fluorescent', 'floresent': 'fluorescent', 'tropy': 'trophy', 'cuboards': 'cupboards', 'drawes': 'drawers',
         'candelebra': 'candelabra', 'candelara': 'candelabra', 'pilar': 'pillar', 'tumeric': 'turmeric', 'corriander': 'coriander', 'extened': 'extended', 'extendable': 'extendable',
         'secound': 'second', 'halbeard': 'halberd', 'inflateable': 'inflatable', 'weaping': 'weeping', 'doormatt': 'doormat', 'dumbell': 'dumbbell', 'orante': 'ornate',
         'electricty': 'electricity', 'pallette': 'pallet', 'credential': 'credenza', 'dowstairs': 'downstairs', 'fluo': 'fluorescent', 'fluor': 'fluorescent', 'cubical': 'cubicle',
         'lilly': 'lily', 'chuch': 'church', 'stlye': 'style', 'jeresey': 'jersey', 'loose': 'loose', 'bbq': 'barbecue', 'wadrobe': 'wardrobe', 'maingate': 'main gate', 'matt': 'mat'}
KEEP = {'tv', 'pc', 'dvd', 'vcr', 'vhs', 'atm', 'ac', 'uv', 'id', 'xl'}


def readable(name):
    n = re.sub(r'\((Clone|Static|VR|Hiding Spot)\)|\]', '', name, flags=re.I)
    n = re.sub(r'(\.\d+|\s*\(\d+\))+$', '', n.strip())
    n = re.sub(r'^(Li(gh?|hg)thouse|Ligthouse)[-_ ](Games[- ](Room|Area)|Dining[- ]Area|Lantern[- ]Room|Maintenance([- ]Room)?|Bedroom[- ](One|Two|1|2)|Bathroom|Entry[- ]House|Interior|Kitchen(?=-(?!stairs|bin))|Breakfast)?[-_ ]*', '', n) or n
    n = re.sub(r'^(prefab(_baked)?|VS_prefab|SM|EDG|GT|LH|WIL|detail|asylum|bleasdale|grafton|graftdon|tanglewood|ridgeview)[_ -]+', '', n, flags=re.I)
    n = re.sub(r'^(prefab(_baked)?|detail)[_ -]+', '', n, flags=re.I)
    dirty = bool(re.search(r'dirty', n, re.I))
    n = re.sub(r'[_-]', ' ', n)
    n = re.sub(r'(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])|(?<=[a-zA-Z])(?=\d)|(?<=\d)(?=[A-Z][a-z])', ' ', n)
    n = re.sub(r'\b(TGL|EDG|WIL|DIN|DIn|Din|TFL|LP|UV ?0|LOD ?\d?|LOD|Static|Variant|Prop|Clean|Dirty|Uv|Deferred|Interact|No Interact|Prefab|Mesh|Realtime|Detail|Unity|UN|Tanglewood|Tangleweood|Riverside|Assemble|Ridgeview|Bleasdale|Grafton|EdgefieldVariant|Edgefield)\b', ' ', n, flags=re.I)
    n = re.sub(r'\b\d+(\.\d+)?(mm|m)?( ?x ?\d+(\.\d+)?m*)+m*\b', ' ', n)
    words = [WORDS.get(w.lower(), w) for w in n.split()]
    words = [w.upper() if w.lower() in KEEP else w if i and re.fullmatch(r'[A-Z]\d*|\d+', w) else w.lower() for i, w in enumerate(words)]
    # numbers and letters that only tell copies apart
    while len(words) > 1 and re.fullmatch(r'0*\d+|[A-Za-z]|[A-Z]\d+', words[-1]):
        words.pop()
    n = ' '.join(re.sub(r'^0+(?=\d)', '', w) for w in words).strip() or name.strip()
    n = n[0].upper() + n[1:]
    return n + (' (dirty)' if dirty else '')


def group(name, path=''):
    low = name.lower()
    return next(g for g, rule in RULES if re.search(rule, low))
