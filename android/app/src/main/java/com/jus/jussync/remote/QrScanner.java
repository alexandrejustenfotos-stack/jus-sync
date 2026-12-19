package com.jus.jussync.remote;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.ImageFormat;
import android.graphics.Paint;
import android.graphics.RectF;
import android.hardware.Camera;
import android.os.SystemClock;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import android.view.View;
import android.widget.FrameLayout;
import com.google.zxing.BinaryBitmap;
import com.google.zxing.DecodeHintType;
import com.google.zxing.PlanarYUVLuminanceSource;
import com.google.zxing.ReaderException;
import com.google.zxing.common.HybridBinarizer;
import com.google.zxing.qrcode.QRCodeReader;
import java.util.Collections;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicBoolean;

@SuppressWarnings("deprecation")
final class QrScanner extends FrameLayout implements SurfaceHolder.Callback {
    interface Listener {
        boolean open(String text);
        void unavailable();
    }

    private final SurfaceView preview;
    private final Listener listener;
    private final ExecutorService decoder = Executors.newSingleThreadExecutor();
    private final AtomicBoolean busy = new AtomicBoolean();
    private Camera camera;
    private boolean active;
    private boolean surfaceReady;
    private boolean finished;
    private int frameWidth;
    private int frameHeight;
    private long lastFrame;

    QrScanner(Context context, Listener listener) {
        super(context);
        this.listener = listener;
        preview = new SurfaceView(context);
        addView(preview);
        addView(new Guide(context));
        preview.getHolder().addCallback(this);
    }

    void resume() {
        active = true;
        start();
    }

    void pause() {
        active = false;
        stop();
    }

    void release() {
        finished = true;
        pause();
        preview.getHolder().removeCallback(this);
        decoder.shutdownNow();
    }

    @Override public void surfaceCreated(SurfaceHolder holder) {
        surfaceReady = true;
        start();
    }

    @Override public void surfaceChanged(SurfaceHolder holder, int format, int width, int height) {}

    @Override public void surfaceDestroyed(SurfaceHolder holder) {
        surfaceReady = false;
        stop();
    }

    private void start() {
        if (finished || !active || !surfaceReady || camera != null) return;
        try {
            int rear = rearCamera();
            Camera.CameraInfo info = new Camera.CameraInfo();
            Camera.getCameraInfo(rear, info);
            camera = Camera.open(rear);
            Camera.Parameters settings = camera.getParameters();
            Camera.Size choice = choosePreview(settings.getSupportedPreviewSizes());
            settings.setPreviewSize(choice.width, choice.height);
            settings.setPreviewFormat(ImageFormat.NV21);
            List<String> focusModes = settings.getSupportedFocusModes();
            if (focusModes != null && focusModes.contains(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE))
                settings.setFocusMode(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE);
            camera.setParameters(settings);
            frameWidth = choice.width;
            frameHeight = choice.height;
            camera.setDisplayOrientation(info.orientation);
            camera.setPreviewDisplay(preview.getHolder());
            for (int i = 0; i < 3; i++)
                camera.addCallbackBuffer(new byte[frameWidth * frameHeight * 3 / 2]);
            camera.setPreviewCallbackWithBuffer(this::decode);
            camera.startPreview();
        } catch (Exception exception) {
            stop();
            listener.unavailable();
        }
    }

    private static int rearCamera() {
        Camera.CameraInfo info = new Camera.CameraInfo();
        for (int i = 0; i < Camera.getNumberOfCameras(); i++) {
            Camera.getCameraInfo(i, info);
            if (info.facing == Camera.CameraInfo.CAMERA_FACING_BACK) return i;
        }
        return 0;
    }

    private static Camera.Size choosePreview(List<Camera.Size> sizes) {
        Camera.Size best = sizes.get(0);
        for (Camera.Size size : sizes)
            if (Math.abs(size.width - 1280) < Math.abs(best.width - 1280)) best = size;
        return best;
    }

    private void decode(byte[] data, Camera source) {
        if (data == null || source != camera) return;
        long now = SystemClock.elapsedRealtime();
        if (now - lastFrame < 180 || !busy.compareAndSet(false, true)) {
            source.addCallbackBuffer(data);
            return;
        }
        lastFrame = now;
        int width = frameWidth, height = frameHeight;
        decoder.execute(() -> {
            String result = null;
            try {
                PlanarYUVLuminanceSource frame = new PlanarYUVLuminanceSource(data, width, height,
                        0, 0, width, height, false);
                result = new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(frame)),
                        Collections.singletonMap(DecodeHintType.TRY_HARDER, Boolean.TRUE)).getText();
            } catch (ReaderException | IllegalArgumentException exception) {
                // Wait for the next preview frame as focus or distance changes.
            }
            String decoded = result;
            post(() -> {
                busy.set(false);
                if (camera != source || finished) return;
                if (decoded != null && listener.open(decoded)) return;
                source.addCallbackBuffer(data);
            });
        });
    }

    private void stop() {
        Camera current = camera;
        camera = null;
        if (current == null) return;
        try {
            current.setPreviewCallbackWithBuffer(null);
            current.stopPreview();
        } catch (RuntimeException exception) {
            // A revoked camera can reject stopPreview and still accept release.
        } finally {
            current.release();
        }
    }

    private static final class Guide extends View {
        private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
        Guide(Context context) {
            super(context);
            setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
        }

        @Override protected void onDraw(Canvas canvas) {
            float size = Math.min(getWidth(), getHeight()) * .74f;
            float x = (getWidth() - size) / 2, y = (getHeight() - size) / 2;
            paint.setStyle(Paint.Style.FILL);
            paint.setColor(0x880C1220);
            canvas.drawRect(0, 0, getWidth(), y, paint);
            canvas.drawRect(0, y + size, getWidth(), getHeight(), paint);
            canvas.drawRect(0, y, x, y + size, paint);
            canvas.drawRect(x + size, y, getWidth(), y + size, paint);
            paint.setColor(Color.rgb(195, 251, 120));
            paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeWidth(3 * getResources().getDisplayMetrics().density);
            canvas.drawRoundRect(new RectF(x, y, x + size, y + size), 12, 12, paint);
        }
    }
}
