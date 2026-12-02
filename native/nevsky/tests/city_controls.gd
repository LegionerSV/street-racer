extends SceneTree

const SCENE := preload("res://Drive.tscn")
var game: Node
var car: RigidBody3D
var meter: ProgressBar
var stage := 0
var tick := 0
var total := 0
var normal_speed := 0.0
var normal_direction: Vector3
var charge := 1.0
var report: FileAccess

func _initialize() -> void:
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("--report="):
			report=FileAccess.open(arg.trim_prefix("--report="),FileAccess.WRITE)
	call_deferred("start")

func start() -> void:
	var scene := SCENE.instantiate()
	root.add_child(scene)
	game=scene.get_node("StreetGame")
	game.BeginDistrict(0)
	physics_frame.connect(step)

func advance() -> void:
	stage+=1
	tick=0

func step() -> void:
	total+=1
	tick+=1
	if total>1700:
		finish("FAIL: управление, этап %d" % stage,1)
		return
	if stage==0:
		car=game.get_node_or_null("Car")
		if not car or car.freeze:
			return
		meter=game.find_children("*","ProgressBar",true,false).front()
		normal_direction=-car.basis.z
		advance()
	elif stage==1 and tick==45:
		Input.action_press("accelerate")
		advance()
	elif stage==2 and tick==105:
		normal_speed=car.linear_velocity.dot(normal_direction)
		if normal_speed<7:
			finish("FAIL: свободный разгон %.2f м/с" % normal_speed,1)
			return
		Input.action_release("accelerate")
		Input.action_press("recover")
		advance()
	elif stage==3:
		if tick==4:
			Input.action_release("recover")
		if tick==45:
			if car.linear_velocity.length()>1:
				finish("FAIL: R не остановил машину",1)
				return
			normal_direction=-car.basis.z
			Input.action_press("boost")
			advance()
	elif stage==4 and tick==105:
		if car.linear_velocity.length()>.6 or meter.value<.99:
			finish("FAIL: Shift без газа дал скорость %.2f м/с и заряд %.3f" % [car.linear_velocity.length(),meter.value],1)
			return
		Input.action_press("accelerate")
		advance()
	elif stage==5 and tick==105:
		var boosted:=car.linear_velocity.dot(normal_direction)
		charge=meter.value
		if boosted<normal_speed+3 or charge>.71:
			finish("FAIL: нитро %.2f м/с, сухой разгон %.2f, заряд %.3f" % [boosted,normal_speed,charge],1)
			return
		trace("PASS: Shift без газа не разгоняет, W %.1f км/ч, W + Shift %.1f км/ч, заряд %.0f%%" % [normal_speed*3.6,boosted*3.6,charge*100])
		Input.action_release("accelerate")
		Input.action_press("brake")
		advance()
	elif stage==6 and tick==180:
		if car.linear_velocity.dot(normal_direction)>-.75 or meter.value<charge:
			finish("FAIL: торможение, задний ход или блокировка расхода нитро",1)
			return
		Input.action_release("brake")
		Input.action_release("boost")
		finish("PASS: торможение, задний ход, восстановление R и блокировка расхода нитро на тормозе",0)

func trace(message: String) -> void:
	print(message)
	if report:
		report.store_line(message)
		report.flush()

func finish(message: String, code: int) -> void:
	trace(message)
	quit(code)
