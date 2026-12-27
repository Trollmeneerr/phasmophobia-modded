"""Where everything is. Other places: set the environment variables."""
import os

GAME = os.environ.get('PHASMO', 'C:/Program Files (x86)/Steam/steamapps/common/Phasmophobia Modded')
DATA = GAME + '/Phasmophobia_Data'
WORK = os.environ.get('MAPMAKER_WORK', 'C:/windows/TEMP/claude/s/556518386914/scratchpad')
SHARE = WORK + '/share'
CACHE = SHARE + '/cache'
SCRIPTS = WORK + '/cache/scripts.pkl'  # script number in globalgamemanagers.assets -> (dll, namespace, class)
HERE = os.path.dirname(os.path.abspath(__file__))
CATALOG = os.path.normpath(HERE + '/../../Data/catalog.tsv')

LEVELS = {62: 'Test_Level', 4: 'Tanglewood_Street_House', 6: 'Edgefield_Street_House', 7: 'Ridgeview_Road_House', 12: 'Willow_Street_House',
          9: 'Bleasdale_Farmhouse', 10: 'Grafton_Farmhouse', 45: 'Nells_Diner', 14: 'Camp_Woodwind', 13: 'Maple_Lodge_Campsite',
          15: 'Point_Hope', 11: 'Prison', 8: 'Brownstone_High_School', 5: 'Sunny_Meadows'}
