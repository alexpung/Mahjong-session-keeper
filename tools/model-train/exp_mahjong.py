"""YOLOX experiment for the app's tile detector: YOLOX-Tiny (or -S with MODEL_SIZE=s) at 640 pixels.

Settings come from the environment so the notebook can set them: DATA_DIR (from prepare_data.py),
OUTPUT_DIR (checkpoints; a Google Drive folder survives a Colab disconnect), EPOCHS, MODEL_SIZE.
"""

import os

from yolox.exp import Exp as MyExp

from prepare_data import CLASSES

SIZES = {"nano": (0.33, 0.25), "tiny": (0.33, 0.375), "s": (0.33, 0.50), "m": (0.67, 0.75)}


class Exp(MyExp):
    def __init__(self):
        super().__init__()
        self.depth, self.width = SIZES[os.environ.get("MODEL_SIZE", "tiny")]
        self.num_classes = len(CLASSES)
        self.data_dir = os.environ.get("DATA_DIR", "data")
        self.train_ann, self.val_ann = "train.json", "val.json"
        self.output_dir = os.environ.get("OUTPUT_DIR", "YOLOX_outputs")
        self.exp_name = "mahjong_" + os.environ.get("MODEL_SIZE", "tiny")

        # The app reads photos at 640 and 960 pixels (longest edge): train round 640, a few sizes each way.
        self.input_size = self.test_size = (640, 640)
        self.multiscale_range = 5
        self.max_epoch = int(os.environ.get("EPOCHS", "100"))
        self.no_aug_epochs = 10
        self.eval_interval = 5
        self.data_num_workers = 2

        # Augmentation: never mirrored (a mirrored 7m is no tile; prepare_data.py adds the turned copies),
        # a little tilt, mosaics of four photos, no mixing of two photos into one.
        self.flip_prob = 0.0
        self.degrees = 10.0
        self.mosaic_scale = (0.5, 1.5)
        self.enable_mixup = False
