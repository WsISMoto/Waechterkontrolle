package de.waechterkontrolle.streife

import android.content.pm.PackageManager
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.view.Gravity
import android.view.ViewGroup.LayoutParams
import android.widget.Button
import android.widget.FrameLayout
import com.journeyapps.barcodescanner.CaptureActivity
import com.journeyapps.barcodescanner.DecoratedBarcodeView

/** QR-Scanner mit Lampe: Knopf zum Schalten, bei Dunkelheit geht sie selbst an. */
class QrScanActivity : CaptureActivity(), SensorEventListener {
    private lateinit var scanner: DecoratedBarcodeView
    private var knopf: Button? = null
    private var an = false
    private var automatik = true

    private val sensoren by lazy { getSystemService(SENSOR_SERVICE) as SensorManager }

    override fun initializeContent(): DecoratedBarcodeView {
        scanner = super.initializeContent()
        if (packageManager.hasSystemFeature(PackageManager.FEATURE_CAMERA_FLASH)) {
            knopf = Button(this).apply {
                text = "Licht an"
                textSize = 18f
                setOnClickListener { automatik = false; schalten(!an) }
            }
            val rand = (24 * resources.displayMetrics.density).toInt()
            addContentView(knopf, FrameLayout.LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.WRAP_CONTENT,
                Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL).apply { setMargins(rand, rand, rand, rand * 3) })
        }
        return scanner
    }

    private fun schalten(ein: Boolean) {
        an = ein
        if (ein) scanner.setTorchOn() else scanner.setTorchOff()
        knopf?.text = if (ein) "Licht aus" else "Licht an"
    }

    override fun onResume() {
        super.onResume()
        if (knopf == null) return
        if (an) scanner.setTorchOn() // die Kamera war zu, die Lampe damit aus
        sensoren.getDefaultSensor(Sensor.TYPE_LIGHT)?.let {
            sensoren.registerListener(this, it, SensorManager.SENSOR_DELAY_NORMAL)
        }
    }

    override fun onPause() {
        sensoren.unregisterListener(this)
        super.onPause()
    }

    // Nur einschalten: mit Lampe wird es heller, Ausschalten würde flackern.
    override fun onSensorChanged(e: SensorEvent) {
        if (automatik && !an && e.values[0] < DUNKEL_LUX) schalten(true)
    }

    override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) = Unit

    private companion object {
        const val DUNKEL_LUX = 10f
    }
}
